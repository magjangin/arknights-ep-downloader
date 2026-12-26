using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using ArknightsEpDownloader.Models;

namespace ArknightsEpDownloader.Services;

public sealed class TitleLocalizationService
{
    private const string EmbeddedResourceName = "ArknightsEpDownloader.Assets.ko_titles.json";
    private static readonly Regex CjkOrKanaRegex = new(@"[\u3040-\u30ff\u3400-\u4dbf\u4e00-\u9fff]", RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromSeconds(1));
    private static readonly Regex InstSuffixRegex = new(@"\s*[\(\[]\s*(instrumental|inst\.?|伴奏)\s*[\)\]]\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromSeconds(1));
    private static readonly JsonSerializerOptions WriteJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly LyricsTranslatorService _translator;
    private readonly Dictionary<string, string> _builtIn = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _cache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _userOverride = new(StringComparer.Ordinal);
    private readonly string _cacheDir;
    private readonly string _cachePath;
    private readonly string _userOverridePath;
    private readonly object _sync = new();

    public TitleLocalizationService(LyricsTranslatorService translator)
    {
        _translator = translator;
        _cacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ArknightsEpDownloader");
        _cachePath = Path.Combine(_cacheDir, "ko_titles_cache.json");
        _userOverridePath = Path.Combine(_cacheDir, "ko_titles_user.json");

        LoadBuiltIn();
        LoadJsonInto(_cachePath, _cache);
        LoadJsonInto(_userOverridePath, _userOverride);
    }

    public string CacheDirectory => _cacheDir;

    public static bool NeedsKoreanTitle(string? text)
        => !string.IsNullOrWhiteSpace(text) && CjkOrKanaRegex.IsMatch(text);

    public string? TryResolveKorean(string? original)
    {
        if (string.IsNullOrWhiteSpace(original)) return null;
        var key = original.Trim();

        lock (_sync)
        {
            if (TryLookupExactNoLock(key, out var exact))
                return exact;

            // "(Instrumental)" 접미사가 붙은 곡은 본제 매핑을 재사용
            var m = InstSuffixRegex.Match(key);
            if (m.Success)
            {
                var baseTitle = key[..m.Index].Trim();
                if (TryLookupExactNoLock(baseTitle, out var baseKo))
                    return $"{baseKo} (Instrumental)";
            }
        }

        return null;
    }

    public void ApplyKnownTranslations(IEnumerable<SongCatalogItem> songs)
    {
        foreach (var song in songs)
        {
            song.KoreanName = TryResolveKorean(song.Name);
            song.KoreanAlbumName = TryResolveKorean(song.AlbumName);
        }
    }

    public async Task<int> TranslateMissingCjkAsync(
        IReadOnlyList<SongCatalogItem> songs,
        Action? onBatchApplied = null,
        CancellationToken ct = default)
    {
        // EP를 먼저 번역하고, OST는 뒤에서 처리
        var ordered = songs.OrderBy(s => s.IsOst ? 1 : 0).ToList();
        var missing = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void Collect(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            var key = text.Trim();
            if (!NeedsKoreanTitle(key)) return;

            var m = InstSuffixRegex.Match(key);
            if (m.Success)
                key = key[..m.Index].Trim();

            if (string.IsNullOrWhiteSpace(key)) return;
            if (TryResolveKorean(key) is not null) return;
            if (seen.Add(key))
                missing.Add(key);
        }

        foreach (var song in ordered)
        {
            Collect(song.Name);
            Collect(song.AlbumName);
        }

        if (missing.Count == 0)
            return 0;

        int translatedTotal = 0;
        const int chunkSize = 25;

        for (int offset = 0; offset < missing.Count; offset += chunkSize)
        {
            ct.ThrowIfCancellationRequested();
            var chunk = missing.Skip(offset).Take(chunkSize).ToList();
            var map = await _translator.TranslateTextsAsync(chunk, ct);

            bool changed = false;
            lock (_sync)
            {
                foreach (var (src, ko) in map)
                {
                    if (!string.IsNullOrWhiteSpace(ko) && !ko.Equals(src, StringComparison.OrdinalIgnoreCase))
                    {
                        _cache[src] = ko.Trim();
                        translatedTotal++;
                        changed = true;
                    }
                }
            }

            if (changed)
            {
                SaveCache();
                onBatchApplied?.Invoke();
            }
        }

        return translatedTotal;
    }

    private bool TryLookupExactNoLock(string key, out string value)
    {
        if (_userOverride.TryGetValue(key, out var u) && !string.IsNullOrWhiteSpace(u))
        {
            value = u;
            return true;
        }
        if (_builtIn.TryGetValue(key, out var b) && !string.IsNullOrWhiteSpace(b))
        {
            value = b;
            return true;
        }
        if (_cache.TryGetValue(key, out var c) && !string.IsNullOrWhiteSpace(c))
        {
            value = c;
            return true;
        }
        value = "";
        return false;
    }

    private void LoadBuiltIn()
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(EmbeddedResourceName);
            if (stream is null) return;
            var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(stream);
            if (dict is null) return;
            foreach (var (k, v) in dict)
            {
                if (!string.IsNullOrWhiteSpace(k) && !string.IsNullOrWhiteSpace(v))
                    _builtIn[k.Trim()] = v.Trim();
            }
        }
        catch
        {
            // 내장 리소스 로드 실패 시 캐시/자동 번역으로 폴백
        }
    }

    private static void LoadJsonInto(string path, Dictionary<string, string> target)
    {
        try
        {
            if (!File.Exists(path)) return;
            var json = File.ReadAllText(path);
            var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            if (dict is null) return;
            foreach (var (k, v) in dict)
            {
                if (!string.IsNullOrWhiteSpace(k) && !string.IsNullOrWhiteSpace(v))
                    target[k.Trim()] = v.Trim();
            }
        }
        catch
        {
            // 손상된 캐시 파일은 무시
        }
    }

    private void SaveCache()
    {
        var tempPath = _cachePath + ".tmp";
        try
        {
            Directory.CreateDirectory(_cacheDir);
            Dictionary<string, string> snapshot;
            lock (_sync)
            {
                snapshot = new Dictionary<string, string>(_cache, StringComparer.Ordinal);
            }
            var json = JsonSerializer.Serialize(snapshot, WriteJsonOptions);
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, _cachePath, overwrite: true);
        }
        catch
        {
            try { File.Delete(tempPath); } catch { }
            // 캐시 저장 실패는 치명적이지 않음
        }
    }
}
