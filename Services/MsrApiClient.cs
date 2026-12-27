using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using ArknightsEpDownloader.Models;

namespace ArknightsEpDownloader.Services;

public sealed class MsrApiClient : IDisposable
{
    private const string BaseUrl = "https://monster-siren.hypergryph.com/api";
    private readonly HttpClient _http;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly Regex OstPattern = new(
        @"(^|[\s\-_:\[\(])ost($|[\s\-_:\]\)])|ost$|原声|soundtrack",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled,
        TimeSpan.FromSeconds(1));

    private static readonly Regex InstPattern = new(
        @"\(instrumental\)|\[instrumental\]|\binstrumental\b|\binst\.?\b|伴奏",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled,
        TimeSpan.FromSeconds(1));

    public MsrApiClient()
    {
        _http = new HttpClient
        {
            Timeout = TimeSpan.FromMinutes(10)
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("ArknightsEpDownloader/1.0");
    }

    public HttpClient Http => _http;

    public async Task<List<SongCatalogItem>> FetchCatalogAsync(CancellationToken ct = default)
    {
        var albumsTask = _http.GetFromJsonAsync<MsrResponse<List<MsrAlbum>>>($"{BaseUrl}/albums", JsonOptions, ct);
        var songsTask = _http.GetFromJsonAsync<MsrResponse<MsrSongListData>>($"{BaseUrl}/songs", JsonOptions, ct);

        await Task.WhenAll(albumsTask, songsTask);

        var albums = albumsTask.Result?.Data ?? [];
        var songs = songsTask.Result?.Data?.List ?? [];

        var albumMap = new Dictionary<string, MsrAlbum>(albums.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var album in albums)
        {
            if (!string.IsNullOrEmpty(album.Cid))
                albumMap.TryAdd(album.Cid, album);
        }
        var result = new List<SongCatalogItem>(songs.Count);

        foreach (var song in songs)
        {
            albumMap.TryGetValue(song.AlbumCid, out var album);
            var albumName = album?.Name?.Trim() ?? "(Unknown Album)";
            var artistList = song.Artists.Count > 0
                ? song.Artists
                : (album?.Artistes ?? []);
            var artists = artistList.Count > 0 ? string.Join(", ", artistList) : "塞壬唱片-MSR";
            var isOst = OstPattern.IsMatch(albumName);
            var isInst = InstPattern.IsMatch(song.Name);

            result.Add(new SongCatalogItem
            {
                Cid = song.Cid,
                Name = song.Name.Trim(),
                AlbumCid = song.AlbumCid,
                AlbumName = albumName,
                Artists = artists,
                CoverUrl = album?.CoverUrl,
                IsOst = isOst,
                IsInstrumental = isInst
            });
        }

        OggDownloadService.MarkDuplicateNames(result);
        return result;
    }

    public async Task<MsrSongDetail?> FetchSongDetailAsync(string cid, CancellationToken ct = default)
    {
        var resp = await _http.GetFromJsonAsync<MsrResponse<MsrSongDetail>>($"{BaseUrl}/song/{Uri.EscapeDataString(cid)}", JsonOptions, ct);
        return resp?.Data;
    }

    public async Task<byte[]?> FetchBytesAsync(string? url, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        return await _http.GetByteArrayAsync(url, ct);
    }

    public async Task<string?> FetchTextAsync(string? url, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        return await _http.GetStringAsync(url, ct);
    }

    public void Dispose() => _http.Dispose();
}
