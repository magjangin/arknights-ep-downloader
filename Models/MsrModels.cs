using System.ComponentModel;
using System.Text.Json.Serialization;
using Avalonia.Media.Imaging;

namespace ArknightsEpDownloader.Models;

public sealed class MsrResponse<T>
{
    [JsonPropertyName("code")]
    public int Code { get; set; }

    [JsonPropertyName("msg")]
    public string? Msg { get; set; }

    [JsonPropertyName("data")]
    public T? Data { get; set; }
}

public sealed class MsrSongListData
{
    [JsonPropertyName("list")]
    public List<MsrSong> List { get; set; } = [];
}

public sealed class MsrAlbum
{
    [JsonPropertyName("cid")]
    public string Cid { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("coverUrl")]
    public string? CoverUrl { get; set; }

    [JsonPropertyName("artistes")]
    public List<string> Artistes { get; set; } = [];
}

public sealed class MsrSong
{
    [JsonPropertyName("cid")]
    public string Cid { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("albumCid")]
    public string AlbumCid { get; set; } = "";

    [JsonPropertyName("artists")]
    public List<string> Artists { get; set; } = [];
}

public sealed class MsrSongDetail
{
    [JsonPropertyName("cid")]
    public string Cid { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("albumCid")]
    public string AlbumCid { get; set; } = "";

    [JsonPropertyName("sourceUrl")]
    public string? SourceUrl { get; set; }

    [JsonPropertyName("lyricUrl")]
    public string? LyricUrl { get; set; }

    [JsonPropertyName("mvUrl")]
    public string? MvUrl { get; set; }

    [JsonPropertyName("mvCoverUrl")]
    public string? MvCoverUrl { get; set; }

    [JsonPropertyName("artists")]
    public List<string> Artists { get; set; } = [];
}

public sealed class SongCatalogItem : INotifyPropertyChanged
{
    private string? _koreanName;
    private string? _koreanAlbumName;
    private Bitmap? _thumbnail;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Cid { get; init; } = "";
    public string Name { get; init; } = "";
    public string AlbumCid { get; init; } = "";
    public string AlbumName { get; init; } = "";
    public string Artists { get; init; } = "";
    public string? CoverUrl { get; init; }
    public bool IsOst { get; init; }
    public bool IsInstrumental { get; init; }

    /// <summary>파일명 뒤에 붙일 곡 번호. 같은 이름의 곡이 또 있을 때만 있다(OggDownloadService.MarkDuplicateNames).</summary>
    public string AlbumFileSuffix { get; internal set; } = "";
    public string FlatFileSuffix { get; internal set; } = "";

    public string? KoreanName
    {
        get => _koreanName;
        set
        {
            if (string.Equals(_koreanName, value, StringComparison.Ordinal)) return;
            _koreanName = value;
            OnPropertyChanged(nameof(KoreanName));
            OnPropertyChanged(nameof(DisplayName));
            OnPropertyChanged(nameof(DisplayLine));
        }
    }

    public string? KoreanAlbumName
    {
        get => _koreanAlbumName;
        set
        {
            if (string.Equals(_koreanAlbumName, value, StringComparison.Ordinal)) return;
            _koreanAlbumName = value;
            OnPropertyChanged(nameof(KoreanAlbumName));
            OnPropertyChanged(nameof(DisplayAlbumName));
            OnPropertyChanged(nameof(SubtitleLine));
            OnPropertyChanged(nameof(DisplayLine));
        }
    }

    public Bitmap? Thumbnail
    {
        get => _thumbnail;
        set
        {
            if (ReferenceEquals(_thumbnail, value)) return;
            _thumbnail = value;
            OnPropertyChanged(nameof(Thumbnail));
        }
    }

    private void OnPropertyChanged(string name)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public string KindTag => IsOst ? "OST" : "EP";

    public string DisplayName =>
        !string.IsNullOrWhiteSpace(KoreanName) && !KoreanName.Equals(Name, StringComparison.OrdinalIgnoreCase)
            ? $"{KoreanName} ({Name})"
            : Name;

    public string DisplayAlbumName =>
        !string.IsNullOrWhiteSpace(KoreanAlbumName) && !KoreanAlbumName.Equals(AlbumName, StringComparison.OrdinalIgnoreCase)
            ? $"{KoreanAlbumName} ({AlbumName})"
            : AlbumName;

    public string SubtitleLine =>
        AlbumName.Equals(Name, StringComparison.OrdinalIgnoreCase)
            ? Artists
            : $"{DisplayAlbumName}  ·  {Artists}";

    public string DisplayLine =>
        AlbumName.Equals(Name, StringComparison.OrdinalIgnoreCase)
            ? $"[{KindTag}] {DisplayName}"
            : $"[{KindTag}] {DisplayName}  —  {DisplayAlbumName}";

    public bool MatchesQuery(string query, string compactQuery)
    {
        return ContainsMatch(Name, query, compactQuery)
            || ContainsMatch(KoreanName, query, compactQuery)
            || ContainsMatch(AlbumName, query, compactQuery)
            || ContainsMatch(KoreanAlbumName, query, compactQuery)
            || ContainsMatch(Artists, query, compactQuery)
            || ContainsMatch(Cid, query, compactQuery);
    }

    private static bool ContainsMatch(string? source, string query, string compactQuery)
    {
        if (string.IsNullOrWhiteSpace(source)) return false;
        if (source.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        if (compactQuery.Length > 0 && source.Replace(" ", "").Contains(compactQuery, StringComparison.OrdinalIgnoreCase))
            return true;
        return false;
    }

    public override string ToString() => DisplayLine;
}

public sealed class DownloadOptions
{
    public string OutputDirectory { get; init; } = "";
    public bool SaveCover { get; init; } = true;
    public bool SaveLyrics { get; init; } = true;
    public bool TranslateLyricsToKorean { get; init; } = true;
    public bool DownloadVideo { get; init; }
    public bool PreferKoreanVideo { get; init; } = true;
    public bool GroupByAlbumFolder { get; init; } = true;
    public bool SkipExisting { get; init; } = true;
    public int OggQuality { get; init; } = 6;
}

public sealed class DownloadResult
{
    public string SongName { get; init; } = "";
    public string OutputPath { get; init; } = "";
    public bool Skipped { get; init; }
    public bool Success { get; init; }
    public string Message { get; init; } = "";
}
