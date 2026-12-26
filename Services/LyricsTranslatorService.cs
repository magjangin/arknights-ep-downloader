using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ArknightsEpDownloader.Services;

public sealed class LyricsTranslatorService
{
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _rateLock = new(1, 1);
    private DateTimeOffset _lastRequestUtc = DateTimeOffset.MinValue;

    private static readonly Regex LrcLineRegex = new(@"^((?:\[\d{1,2}:\d{2}(?:[.:]\d{1,3})?\])+)(.*)$", RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromSeconds(1));
    private static readonly TimeSpan MinRequestInterval = TimeSpan.FromMilliseconds(450);
    private static readonly int[] RetryBackoffSeconds = [2, 5, 10, 20];

    public LyricsTranslatorService(HttpClient http)
    {
        _http = http;
    }

    public async Task<string> TranslateLrcToKoreanBilingualAsync(string lrcContent, CancellationToken ct = default)
    {
        var rawLines = lrcContent.Replace("\r\n", "\n").Split('\n');
        var parsed = new List<(string Raw, string Timestamp, string Text)>(rawLines.Length);
        var uniqueTexts = new List<string>();
        var uniqueSet = new HashSet<string>(StringComparer.Ordinal);

        for (int i = 0; i < rawLines.Length; i++)
        {
            var line = rawLines[i];
            var m = LrcLineRegex.Match(line);
            if (m.Success)
            {
                var ts = m.Groups[1].Value;
                var text = m.Groups[2].Value.Trim();
                parsed.Add((line, ts, text));
                if (!string.IsNullOrWhiteSpace(text) && uniqueSet.Add(text))
                    uniqueTexts.Add(text);
            }
            else
            {
                parsed.Add((line, "", ""));
            }
        }

        if (uniqueTexts.Count == 0)
            return lrcContent;

        // 중복 줄을 제거한 고유 텍스트만 최대 25줄 / 1600자 단위로 묶어 요청 횟수를 최소화
        var translatedByText = await TranslateTextsAsync(uniqueTexts, ct);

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
            if (!string.IsNullOrWhiteSpace(text) && translatedByText.TryGetValue(text, out var ko) && !string.IsNullOrWhiteSpace(ko))
            {
                if (!ko.Equals(text, StringComparison.OrdinalIgnoreCase))
                    sb.AppendLine($"{ts}{ko}");
            }
        }

        return sb.ToString();
    }

    public async Task<Dictionary<string, string>> TranslateTextsAsync(IReadOnlyList<string> texts, CancellationToken ct = default)
    {
        var uniqueTexts = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in texts)
        {
            var trimmed = raw?.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed) && seen.Add(trimmed))
                uniqueTexts.Add(trimmed);
        }

        var translatedByText = new Dictionary<string, string>(StringComparer.Ordinal);
        if (uniqueTexts.Count == 0)
            return translatedByText;

        var batches = BuildBatches(uniqueTexts, maxLines: 25, maxChars: 1600);
        foreach (var batch in batches)
        {
            ct.ThrowIfCancellationRequested();
            await TranslateBatchRecursiveAsync(batch, translatedByText, ct);
        }

        return translatedByText;
    }

    private static List<List<string>> BuildBatches(List<string> lines, int maxLines, int maxChars)
    {
        var batches = new List<List<string>>();
        var current = new List<string>();
        int currentChars = 0;

        foreach (var line in lines)
        {
            if (current.Count > 0 && (current.Count >= maxLines || currentChars + line.Length + 1 > maxChars))
            {
                batches.Add(current);
                current = new List<string>();
                currentChars = 0;
            }

            current.Add(line);
            currentChars += line.Length + 1;
        }

        if (current.Count > 0)
            batches.Add(current);

        return batches;
    }

    private async Task TranslateBatchRecursiveAsync(
        List<string> batch,
        Dictionary<string, string> results,
        CancellationToken ct)
    {
        if (batch.Count == 0) return;

        if (batch.Count == 1)
        {
            results[batch[0]] = await TranslateSingleAsync(batch[0], ct);
            return;
        }

        var translatedBatch = await TranslateBatchAsync(batch, ct);
        if (translatedBatch.Count == batch.Count)
        {
            for (int j = 0; j < batch.Count; j++)
                results[batch[j]] = translatedBatch[j];
            return;
        }

        // 줄 수가 어긋나면 한 번에 1줄씩 폭주시키지 않고 반씩 분할(이분 탐색)해 요청 수를 억제
        int mid = batch.Count / 2;
        await TranslateBatchRecursiveAsync(batch.GetRange(0, mid), results, ct);
        await TranslateBatchRecursiveAsync(batch.GetRange(mid, batch.Count - mid), results, ct);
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

        for (int attempt = 0; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();

            HttpResponseMessage resp;
            await _rateLock.WaitAsync(ct);
            try
            {
                var elapsed = DateTimeOffset.UtcNow - _lastRequestUtc;
                if (elapsed < MinRequestInterval)
                    await Task.Delay(MinRequestInterval - elapsed, ct);

                resp = await _http.GetAsync(url, ct);
                _lastRequestUtc = DateTimeOffset.UtcNow;
            }
            finally
            {
                _rateLock.Release();
            }

            using (resp)
            {
                if ((resp.StatusCode == HttpStatusCode.TooManyRequests || resp.StatusCode == HttpStatusCode.ServiceUnavailable)
                    && attempt < RetryBackoffSeconds.Length)
                {
                    var delay = GetRetryDelay(resp, attempt);
                    await Task.Delay(delay, ct);
                    continue;
                }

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
    }

    private static TimeSpan GetRetryDelay(HttpResponseMessage resp, int attempt)
    {
        if (resp.Headers.RetryAfter?.Delta is TimeSpan delta && delta > TimeSpan.Zero)
            return delta > TimeSpan.FromSeconds(30) ? TimeSpan.FromSeconds(30) : delta;

        if (resp.Headers.RetryAfter?.Date is DateTimeOffset date)
        {
            var diff = date - DateTimeOffset.UtcNow;
            if (diff > TimeSpan.Zero)
                return diff > TimeSpan.FromSeconds(30) ? TimeSpan.FromSeconds(30) : diff;
        }

        int jitterMs = Random.Shared.Next(150, 600);
        return TimeSpan.FromSeconds(RetryBackoffSeconds[attempt]) + TimeSpan.FromMilliseconds(jitterMs);
    }
}
