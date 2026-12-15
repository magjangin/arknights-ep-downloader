using System.Text.Json.Serialization;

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

public sealed class SongCatalogItem
{
    public string Cid { get; init; } = "";
    public string Name { get; init; } = "";
    public string AlbumCid { get; init; } = "";
    public string AlbumName { get; init; } = "";
    public string Artists { get; init; } = "";
    public string? CoverUrl { get; init; }
    public bool IsOst { get; init; }
    public bool IsInstrumental { get; init; }

    public string KindTag => IsOst ? "OST" : "EP";
    public string DisplayLine => $"[{KindTag}] {Name}  —  {AlbumName}";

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
