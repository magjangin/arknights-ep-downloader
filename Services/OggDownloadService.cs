using System.Diagnostics;
using ArknightsEpDownloader.Models;

namespace ArknightsEpDownloader.Services;

public sealed class OggDownloadService
{
    private readonly MsrApiClient _api;

    public OggDownloadService(MsrApiClient api)
    {
        _api = api;
    }

    public static string? ResolveFfmpegPath()
    {
        var candidates = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe"),
            @"C:\ffmpeg\bin\ffmpeg.exe"
        };

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = dir.Trim().Trim('"');
            if (!string.IsNullOrEmpty(trimmed))
                candidates.Add(Path.Combine(trimmed, "ffmpeg.exe"));
        }

        return candidates.FirstOrDefault(File.Exists);
    }

    public static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        cleaned = cleaned.TrimEnd('.', ' ');
        return string.IsNullOrWhiteSpace(cleaned) ? "untitled" : cleaned;
    }

    public async Task<DownloadResult> DownloadAsOggAsync(
        SongCatalogItem item,
        DownloadOptions options,
        Action<string>? onLog = null,
        CancellationToken ct = default)
    {
        var ffmpegPath = ResolveFfmpegPath();
        if (ffmpegPath is null)
        {
            return new DownloadResult
            {
                SongName = item.Name,
                Success = false,
                Message = "ffmpeg.exe를 찾을 수 없습니다. PATH 또는 C:\\ffmpeg\\bin\\ffmpeg.exe를 확인하세요."
            };
        }

        var safeAlbum = SanitizeFileName(item.AlbumName);
        var safeSong = SanitizeFileName(item.Name);

        var targetDir = options.GroupByAlbumFolder
            ? Path.Combine(options.OutputDirectory, safeAlbum)
            : options.OutputDirectory;
        Directory.CreateDirectory(targetDir);

        var oggPath = Path.Combine(targetDir, $"{safeSong}.ogg");
        if (options.SkipExisting && File.Exists(oggPath) && new FileInfo(oggPath).Length > 0)
        {
            onLog?.Invoke($"[건너뜀] {item.Name} (이미 존재)");
            return new DownloadResult
            {
                SongName = item.Name,
                OutputPath = oggPath,
                Skipped = true,
                Success = true,
                Message = "이미 존재하여 건너뜀"
            };
        }

        var detail = await _api.FetchSongDetailAsync(item.Cid, ct);
        if (detail is null || string.IsNullOrWhiteSpace(detail.SourceUrl))
        {
            return new DownloadResult
            {
                SongName = item.Name,
                Success = false,
                Message = "음원 URL을 가져오지 못했습니다."
            };
        }

        var srcExt = Path.GetExtension(new Uri(detail.SourceUrl).AbsolutePath);
        if (string.IsNullOrWhiteSpace(srcExt)) srcExt = ".wav";

        var tempSrc = Path.Combine(Path.GetTempPath(), $"msr_{item.Cid}_{Guid.NewGuid():N}{srcExt}");
        try
        {
            onLog?.Invoke($"[다운로드] {item.Name} ({srcExt.TrimStart('.').ToUpperInvariant()})...");
            using (var resp = await _api.Http.GetAsync(detail.SourceUrl, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                resp.EnsureSuccessStatusCode();
                await using var netStream = await resp.Content.ReadAsStreamAsync(ct);
                await using var fileStream = new FileStream(tempSrc, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
                await netStream.CopyToAsync(fileStream, ct);
            }

            onLog?.Invoke($"[OGG 변환] {item.Name}...");
            var quality = Math.Clamp(options.OggQuality, 0, 10);
            var psi = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };
            psi.ArgumentList.Add("-y");
            psi.ArgumentList.Add("-i");
            psi.ArgumentList.Add(tempSrc);
            psi.ArgumentList.Add("-vn");
            psi.ArgumentList.Add("-c:a");
            psi.ArgumentList.Add("libvorbis");
            psi.ArgumentList.Add("-q:a");
            psi.ArgumentList.Add(quality.ToString());
            psi.ArgumentList.Add("-metadata");
            psi.ArgumentList.Add($"title={item.Name}");
            psi.ArgumentList.Add("-metadata");
            psi.ArgumentList.Add($"artist={item.Artists}");
            psi.ArgumentList.Add("-metadata");
            psi.ArgumentList.Add($"album={item.AlbumName}");
            psi.ArgumentList.Add(oggPath);

            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("ffmpeg 실행 실패");
            var stderrTask = proc.StandardError.ReadToEndAsync(ct);
            await proc.WaitForExitAsync(ct);
            var stderr = await stderrTask;

            if (proc.ExitCode != 0 || !File.Exists(oggPath))
            {
                return new DownloadResult
                {
                    SongName = item.Name,
                    Success = false,
                    Message = $"ffmpeg 변환 실패 (code={proc.ExitCode}): {stderr.Split('\n').LastOrDefault(l => !string.IsNullOrWhiteSpace(l))?.Trim()}"
                };
            }

            if (options.SaveCover && !string.IsNullOrWhiteSpace(item.CoverUrl))
            {
                var coverExt = Path.GetExtension(new Uri(item.CoverUrl).AbsolutePath);
                if (string.IsNullOrWhiteSpace(coverExt)) coverExt = ".jpg";
                var coverName = options.GroupByAlbumFolder ? $"cover{coverExt}" : $"{safeSong}{coverExt}";
                var coverPath = Path.Combine(targetDir, coverName);
                if (!File.Exists(coverPath))
                {
                    try
                    {
                        var coverBytes = await _api.FetchBytesAsync(item.CoverUrl, ct);
                        if (coverBytes is { Length: > 0 })
                            await File.WriteAllBytesAsync(coverPath, coverBytes, ct);
                    }
                    catch
                    {
                        // 커버 실패는 음원 다운로드 성공을 막지 않음
                    }
                }
            }

            if (options.SaveLyrics && !string.IsNullOrWhiteSpace(detail.LyricUrl))
            {
                var lrcPath = Path.Combine(targetDir, $"{safeSong}.lrc");
                if (!File.Exists(lrcPath))
                {
                    try
                    {
                        var lrcText = await _api.FetchTextAsync(detail.LyricUrl, ct);
                        if (!string.IsNullOrWhiteSpace(lrcText))
                            await File.WriteAllTextAsync(lrcPath, lrcText, ct);
                    }
                    catch
                    {
                        // 가사 실패는 음원 다운로드 성공을 막지 않음
                    }
                }
            }

            var sizeMb = new FileInfo(oggPath).Length / (1024.0 * 1024.0);
            onLog?.Invoke($"[완료] {safeSong}.ogg ({sizeMb:F2} MB)");
            return new DownloadResult
            {
                SongName = item.Name,
                OutputPath = oggPath,
                Success = true,
                Message = $"완료 ({sizeMb:F2} MB)"
            };
        }
        finally
        {
            if (File.Exists(tempSrc))
            {
                try { File.Delete(tempSrc); } catch { }
            }
        }
    }
}
