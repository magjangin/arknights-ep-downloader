using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ArknightsEpDownloader.Services;

public sealed class LyricsTranslatorService
{
    private readonly HttpClient _http;
    private static readonly Regex LrcLineRegex = new(@"^((?:\[\d{1,2}:\d{2}(?:[.:]\d{1,3})?\])+)(.*)$", RegexOptions.Compiled);

    public LyricsTranslatorService(HttpClient http)
    {
        _http = http;
    }

    public async Task<string> TranslateLrcToKoreanBilingualAsync(string lrcContent, CancellationToken ct = default)
    {
        var rawLines = lrcContent.Replace("\r\n", "\n").Split('\n');
        var parsed = new List<(string Raw, string Timestamp, string Text)>(rawLines.Length);
        var toTranslateIndices = new List<int>();

        for (int i = 0; i < rawLines.Length; i++)
        {
            var line = rawLines[i];
            var m = LrcLineRegex.Match(line);
            if (m.Success)
            {
                var ts = m.Groups[1].Value;
                var text = m.Groups[2].Value.Trim();
                parsed.Add((line, ts, text));
                if (!string.IsNullOrWhiteSpace(text))
                    toTranslateIndices.Add(i);
            }
            else
            {
                parsed.Add((line, "", ""));
            }
        }

        if (toTranslateIndices.Count == 0)
            return lrcContent;

        var translatedMap = new Dictionary<int, string>();
        const int batchSize = 18;

        for (int offset = 0; offset < toTranslateIndices.Count; offset += batchSize)
        {
            ct.ThrowIfCancellationRequested();
            var batchIndices = toTranslateIndices.Skip(offset).Take(batchSize).ToList();
            var batchTexts = batchIndices.Select(idx => parsed[idx].Text).ToList();

            var translatedBatch = await TranslateBatchAsync(batchTexts, ct);
            if (translatedBatch.Count == batchIndices.Count)
            {
                for (int j = 0; j < batchIndices.Count; j++)
                    translatedMap[batchIndices[j]] = translatedBatch[j];
            }
            else
            {
                // 줄 수가 어긋나면 안전하게 1줄씩 번역
                foreach (var idx in batchIndices)
                {
                    ct.ThrowIfCancellationRequested();
                    var single = await TranslateSingleAsync(parsed[idx].Text, ct);
                    translatedMap[idx] = single;
                }
            }
        }

        var sb = new StringBuilder(lrcContent.Length * 2);
        for (int i = 0; i < parsed.Count; i++)
        {
            var (raw, ts, text) = parsed[i];
            if (string.IsNullOrEmpty(ts))
            {
                sb.AppendLine(raw);
                continue;
            }

            sb.AppendLine($"{ts}{text}");
            if (!string.IsNullOrWhiteSpace(text) && translatedMap.TryGetValue(i, out var ko) && !string.IsNullOrWhiteSpace(ko))
            {
                if (!ko.Equals(text, StringComparison.OrdinalIgnoreCase))
                    sb.AppendLine($"{ts}{ko}");
            }
        }

        return sb.ToString();
    }

    private async Task<List<string>> TranslateBatchAsync(List<string> lines, CancellationToken ct)
    {
        var joined = string.Join("\n", lines);
        var translated = await TranslateSingleAsync(joined, ct);
        return translated
            .Replace("\r\n", "\n")
            .Split('\n')
            .Select(s => s.Trim())
            .ToList();
    }

    private async Task<string> TranslateSingleAsync(string text, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var url = $"https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl=ko&dt=t&q={Uri.EscapeDataString(text)}";
        using var resp = await _http.GetAsync(url, ct);
        resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadAsStringAsync(ct);

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0)
            return text;

        var sentences = root[0];
        if (sentences.ValueKind != JsonValueKind.Array)
            return text;

        var sb = new StringBuilder();
        foreach (var seg in sentences.EnumerateArray())
        {
            if (seg.ValueKind == JsonValueKind.Array && seg.GetArrayLength() > 0 && seg[0].ValueKind == JsonValueKind.String)
                sb.Append(seg[0].GetString());
        }
        return sb.ToString().Trim();
    }
}
