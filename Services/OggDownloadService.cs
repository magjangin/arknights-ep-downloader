using System.Diagnostics;
using System.Globalization;
using ArknightsEpDownloader.Models;

namespace ArknightsEpDownloader.Services;

public sealed class OggDownloadService
{
    private readonly MsrApiClient _api;
    private readonly LyricsTranslatorService _translator;

    public OggDownloadService(MsrApiClient api)
    {
        _api = api;
        _translator = new LyricsTranslatorService(api.Http);
    }

    public LyricsTranslatorService Translator => _translator;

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

    public static string? ResolveYtDlpPath()
    {
        var candidates = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "yt-dlp.exe")
        };

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = dir.Trim().Trim('"');
            if (!string.IsNullOrEmpty(trimmed))
                candidates.Add(Path.Combine(trimmed, "yt-dlp.exe"));
        }

        var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrEmpty(localApp))
        {
            var pyRoot = Path.Combine(localApp, "Programs", "Python");
            if (Directory.Exists(pyRoot))
            {
                foreach (var pyDir in Directory.GetDirectories(pyRoot, "Python*"))
                    candidates.Add(Path.Combine(pyDir, "Scripts", "yt-dlp.exe"));
            }
        }

        return candidates.FirstOrDefault(File.Exists);
    }

    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    public static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        cleaned = cleaned.TrimEnd('.', ' ');
        if (string.IsNullOrWhiteSpace(cleaned))
            return "untitled";

        var baseName = cleaned.Split('.', 2)[0].TrimEnd(' ');
        if (ReservedDeviceNames.Contains(baseName))
            cleaned = "_" + cleaned;

        return cleaned;
    }

    /// <summary>확장자를 뺀 파일명. 앨범 폴더로 나누지 않으면 다른 앨범의 같은 이름과도 겹치므로 따로 본다.</summary>
    public static string FileStem(SongCatalogItem item, bool groupByAlbumFolder)
        => SanitizeFileName(item.Name) + (groupByAlbumFolder ? item.AlbumFileSuffix : item.FlatFileSuffix);

    /// <summary>
    /// 이름이 같은 곡에 곡 번호를 붙인다. 전에는 같은 앨범의 "意难平" 두 곡 중 뒤엣것이 "이미 존재"로 빠져 받을 수 없었다.
    /// 번호가 가장 작은 곡은 원래 이름을 그대로 써서 전에 받은 파일과 어긋나지 않는다.
    /// </summary>
    public static void MarkDuplicateNames(IEnumerable<SongCatalogItem> catalog)
    {
        var albumNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var flatNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in catalog.OrderBy(x => x.Cid, StringComparer.Ordinal))
        {
            var song = SanitizeFileName(item.Name);
            item.AlbumFileSuffix = albumNames.Add($"{SanitizeFileName(item.AlbumName)}/{song}") ? "" : $" ({item.Cid})";
            item.FlatFileSuffix = flatNames.Add(song) ? "" : $" ({item.Cid})";
        }
    }

    private static string GetUrlExtension(string url, string fallback)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            var ext = Path.GetExtension(uri.AbsolutePath);
            if (!string.IsNullOrWhiteSpace(ext))
                return ext;
        }
        return fallback;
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
        var safeSong = FileStem(item, options.GroupByAlbumFolder);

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

        var srcExt = GetUrlExtension(detail.SourceUrl, ".wav");

        var tempSrc = Path.Combine(Path.GetTempPath(), $"msr_{item.Cid}_{Guid.NewGuid():N}{srcExt}");
        // 끝까지 변환된 파일만 최종 이름을 갖게 한다. 취소·실패로 남은 반쪽 파일이 다음에 "이미 존재"로 건너뛰어진다.
        var tempOgg = Path.Combine(targetDir, $"{safeSong}.part.ogg");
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
            psi.ArgumentList.Add(quality.ToString(CultureInfo.InvariantCulture));
            psi.ArgumentList.Add("-metadata");
            psi.ArgumentList.Add($"title={item.Name}");
            psi.ArgumentList.Add("-metadata");
            psi.ArgumentList.Add($"artist={item.Artists}");
            psi.ArgumentList.Add("-metadata");
            psi.ArgumentList.Add($"album={item.AlbumName}");
            psi.ArgumentList.Add(tempOgg);

            var (exitCode, _, stderr) = await RunToolAsync(psi, ct, TimeSpan.FromMinutes(10));
            if (exitCode != 0 || !File.Exists(tempOgg))
            {
                return new DownloadResult
                {
                    SongName = item.Name,
                    Success = false,
                    Message = $"ffmpeg 변환 실패 (code={exitCode}): {stderr.Split('\n').LastOrDefault(l => !string.IsNullOrWhiteSpace(l))?.Trim()}"
                };
            }

            File.Move(tempOgg, oggPath, overwrite: true);

            if (options.SaveCover && !string.IsNullOrWhiteSpace(item.CoverUrl))
            {
                var coverExt = GetUrlExtension(item.CoverUrl, ".jpg");
                var coverName = options.GroupByAlbumFolder ? $"cover{coverExt}" : $"{safeSong}{coverExt}";
                var coverPath = Path.Combine(targetDir, coverName);
                if (!File.Exists(coverPath))
                {
                    var tempCover = coverPath + ".tmp";
                    try
                    {
                        var coverBytes = await _api.FetchBytesAsync(item.CoverUrl, ct);
                        if (coverBytes is { Length: > 0 })
                        {
                            await File.WriteAllBytesAsync(tempCover, coverBytes, ct);
                            File.Move(tempCover, coverPath, overwrite: true);
                        }
                    }
                    catch (Exception) when (!ct.IsCancellationRequested)
                    {
                        // 커버 실패는 음원 다운로드 성공을 막지 않음
                    }
                    finally
                    {
                        TryDelete(tempCover);
                    }
                }
            }

            if (options.SaveLyrics && !string.IsNullOrWhiteSpace(detail.LyricUrl))
            {
                await SaveLyricsFilesAsync(targetDir, safeSong, detail.LyricUrl, options, onLog, ct);
            }

            var sizeMb = new FileInfo(oggPath).Length / (1024.0 * 1024.0);
            onLog?.Invoke($"[완료] {safeSong}.ogg ({sizeMb:F2} MB)");

            if (options.DownloadVideo)
            {
                var vidRes = await DownloadEpVideoAsync(item, detail, options, onLog, ct);
                if (!vidRes.Success)
                    onLog?.Invoke($"[영상 경고] {item.Name}: {vidRes.Message}");
            }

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
            TryDelete(tempSrc);
            TryDelete(tempOgg);
        }
    }

    private static async Task WriteTextAtomicAsync(string targetPath, string content, CancellationToken ct)
    {
        var tempPath = targetPath + ".tmp";
        try
        {
            await File.WriteAllTextAsync(tempPath, content, ct);
            File.Move(tempPath, targetPath, overwrite: true);
        }
        finally
        {
            TryDelete(tempPath);
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>외부 도구를 끝까지 실행한다. 취소하거나 타임아웃되면 프로세스(와 자식)도 함께 끝낸다.</summary>
    public static async Task<(int ExitCode, string StdOut, string StdErr)> RunToolAsync(
        ProcessStartInfo psi,
        CancellationToken ct,
        TimeSpan? timeout = null)
    {
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"{Path.GetFileName(psi.FileName)} 실행 실패");
        var stdout = proc.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderr = proc.StandardError.ReadToEndAsync(CancellationToken.None);
        using var timeoutCts = timeout is { } t ? CancellationTokenSource.CreateLinkedTokenSource(ct) : null;
        if (timeoutCts is not null && timeout is { } limit)
            timeoutCts.CancelAfter(limit);
        var effectiveCt = timeoutCts?.Token ?? ct;
        try
        {
            await proc.WaitForExitAsync(effectiveCt);
        }
        catch (OperationCanceledException)
        {
            try
            {
                proc.Kill(entireProcessTree: true);
                using var killWaitCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await proc.WaitForExitAsync(killWaitCts.Token);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or OperationCanceledException) { } // 그 사이 스스로 끝났거나 종료 대기 한도 초과
            if (timeoutCts is not null && timeoutCts.IsCancellationRequested && !ct.IsCancellationRequested)
                throw new TimeoutException($"{Path.GetFileName(psi.FileName)} 실행 시간이 초과되었습니다 ({timeout}).");
            throw;
        }
        return (proc.ExitCode, await stdout, await stderr);
    }

    private static readonly string[] OfficialUploaderHints =
    [
        "Arknights Official",
        "Yostar",
        "명일방주",
        "アークナイツ",
        "Hypergryph",
        "Monster Siren",
        "塞壬唱片",
        "明日方舟"
    ];

    public async Task<DownloadResult> DownloadEpVideoAsync(
        SongCatalogItem item,
        MsrSongDetail? detail,
        DownloadOptions options,
        Action<string>? onLog = null,
        CancellationToken ct = default)
    {
        var safeAlbum = SanitizeFileName(item.AlbumName);
        var safeSong = FileStem(item, options.GroupByAlbumFolder);

        var targetDir = options.GroupByAlbumFolder
            ? Path.Combine(options.OutputDirectory, safeAlbum)
            : options.OutputDirectory;
        Directory.CreateDirectory(targetDir);

        var mp4Path = Path.Combine(targetDir, $"{safeSong}.mp4");
        if (options.SkipExisting && File.Exists(mp4Path) && new FileInfo(mp4Path).Length > 0)
        {
            onLog?.Invoke($"[영상 건너뜀] {safeSong}.mp4 (이미 존재)");
            return new DownloadResult
            {
                SongName = item.Name,
                OutputPath = mp4Path,
                Skipped = true,
                Success = true,
                Message = "이미 존재하여 건너뜀"
            };
        }

        detail ??= await _api.FetchSongDetailAsync(item.Cid, ct);

        // 1. Monster Siren 공식 mvUrl 우선
        if (!string.IsNullOrWhiteSpace(detail?.MvUrl))
        {
            onLog?.Invoke($"[영상 다운로드] MSR 공식 MV: {item.Name}...");
            var tempMp4 = mp4Path + ".part";
            try
            {
                using (var resp = await _api.Http.GetAsync(detail.MvUrl, HttpCompletionOption.ResponseHeadersRead, ct))
                {
                    resp.EnsureSuccessStatusCode();
                    await using var netStream = await resp.Content.ReadAsStreamAsync(ct);
                    await using var fileStream = new FileStream(tempMp4, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
                    await netStream.CopyToAsync(fileStream, ct);
                }
                File.Move(tempMp4, mp4Path, overwrite: true);
            }
            finally
            {
                TryDelete(tempMp4);
            }

            var mb = new FileInfo(mp4Path).Length / (1024.0 * 1024.0);
            onLog?.Invoke($"[영상 완료] {safeSong}.mp4 ({mb:F2} MB)");
            return new DownloadResult
            {
                SongName = item.Name,
                OutputPath = mp4Path,
                Success = true,
                Message = $"MSR MV 완료 ({mb:F2} MB)"
            };
        }

        // 2. YouTube 공식 EP 영상 검색 (yt-dlp)
        var ytDlp = ResolveYtDlpPath();
        if (ytDlp is null)
        {
            return new DownloadResult
            {
                SongName = item.Name,
                Success = false,
                Message = "yt-dlp.exe를 찾을 수 없습니다."
            };
        }

        var queries = new List<string>();
        if (options.PreferKoreanVideo)
            queries.Add($"ytsearch3:명일방주 EP {item.Name}");
        queries.Add($"ytsearch5:Arknights EP {item.Name}");

        var candidates = new List<(string Id, string Title, string Uploader, string Duration)>();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var searchQuery in queries)
        {
            onLog?.Invoke($"[영상 검색] {searchQuery.Split(':', 2)[1]}...");
            var found = await SearchYouTubeAsync(ytDlp, searchQuery, ct);
            foreach (var c in found)
            {
                if (seenIds.Add(c.Id))
                    candidates.Add(c);
            }
            // 한국 공식 채널 [자막] 영상이 이미 잡혔으면 글로벌 검색 생략
            if (options.PreferKoreanVideo && candidates.Any(c => ScoreVideoCandidate(item.Name, c.Title, c.Uploader, true) >= 140))
                break;
        }

        if (candidates.Count == 0)
        {
            return new DownloadResult
            {
                SongName = item.Name,
                Success = false,
                Message = "YouTube에서 일치하는 EP 영상을 찾지 못했습니다."
            };
        }

        var best = candidates
            .OrderByDescending(c => ScoreVideoCandidate(item.Name, c.Title, c.Uploader, options.PreferKoreanVideo))
            .First();

        var videoUrl = $"https://www.youtube.com/watch?v={Uri.EscapeDataString(best.Id)}";
        onLog?.Invoke($"[영상 선택] {best.Title} ({best.Uploader}, {best.Duration})");

        var dlPsi = new ProcessStartInfo
        {
            FileName = ytDlp,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        dlPsi.ArgumentList.Add("-f");
        dlPsi.ArgumentList.Add("bv*[ext=mp4]+ba[ext=m4a]/b[ext=mp4]/bv*+ba/b");
        dlPsi.ArgumentList.Add("--merge-output-format");
        dlPsi.ArgumentList.Add("mp4");
        dlPsi.ArgumentList.Add("--no-warnings");
        dlPsi.ArgumentList.Add("--force-overwrites");
        // 받기 전체 시간은 제한하지 않는다(느린 회선에서 정상 다운로드가 끊긴다). 응답이 없는 연결만 끊는다.
        dlPsi.ArgumentList.Add("--socket-timeout");
        dlPsi.ArgumentList.Add("30");
        var ffmpegPath = ResolveFfmpegPath();
        if (ffmpegPath is not null)
        {
            dlPsi.ArgumentList.Add("--ffmpeg-location");
            dlPsi.ArgumentList.Add(Path.GetDirectoryName(ffmpegPath)!);
        }
        dlPsi.ArgumentList.Add("-o");
        dlPsi.ArgumentList.Add(mp4Path);
        dlPsi.ArgumentList.Add(videoUrl);

        var (dlExitCode, _, dlErr) = await RunToolAsync(dlPsi, ct);
        if (dlExitCode != 0 || !File.Exists(mp4Path))
        {
            return new DownloadResult
            {
                SongName = item.Name,
                Success = false,
                Message = $"영상 다운로드 실패 (code={dlExitCode}): {dlErr.Split('\n').LastOrDefault(l => !string.IsNullOrWhiteSpace(l))?.Trim()}"
            };
        }

        var sizeMb2 = new FileInfo(mp4Path).Length / (1024.0 * 1024.0);
        onLog?.Invoke($"[영상 완료] {safeSong}.mp4 ({sizeMb2:F2} MB)");
        return new DownloadResult
        {
            SongName = item.Name,
            OutputPath = mp4Path,
            Success = true,
            Message = $"영상 완료 ({sizeMb2:F2} MB)"
        };
    }

    public async Task SaveLyricsFilesAsync(
        string targetDir,
        string safeSong,
        string lyricUrl,
        DownloadOptions options,
        Action<string>? onLog = null,
        CancellationToken ct = default)
    {
        var lrcPath = Path.Combine(targetDir, $"{safeSong}.lrc");
        var koLrcPath = Path.Combine(targetDir, $"{safeSong}.ko.lrc");
        string? lrcText = null;

        try
        {
            if (File.Exists(lrcPath))
            {
                lrcText = await File.ReadAllTextAsync(lrcPath, ct);
            }
            else
            {
                lrcText = await _api.FetchTextAsync(lyricUrl, ct);
                if (!string.IsNullOrWhiteSpace(lrcText))
                    await WriteTextAtomicAsync(lrcPath, lrcText, ct);
            }

            if (options.TranslateLyricsToKorean && !string.IsNullOrWhiteSpace(lrcText) && (!options.SkipExisting || !File.Exists(koLrcPath)))
            {
                onLog?.Invoke($"[가사 번역] {safeSong}.ko.lrc 생성 중...");
                var koLrc = await _translator.TranslateLrcToKoreanBilingualAsync(lrcText, ct);
                await WriteTextAtomicAsync(koLrcPath, koLrc, ct);
                onLog?.Invoke($"[가사 완료] {safeSong}.ko.lrc");
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            onLog?.Invoke($"[가사 경고] {safeSong}: {ex.Message}");
        }
    }

    private static async Task<List<(string Id, string Title, string Uploader, string Duration)>> SearchYouTubeAsync(
        string ytDlp, string searchQuery, CancellationToken ct)
    {
        var searchPsi = new ProcessStartInfo
        {
            FileName = ytDlp,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        searchPsi.ArgumentList.Add(searchQuery);
        searchPsi.ArgumentList.Add("--flat-playlist");
        searchPsi.ArgumentList.Add("--no-warnings");
        searchPsi.ArgumentList.Add("--print");
        searchPsi.ArgumentList.Add("%(id)s\t%(title)s\t%(uploader)s\t%(duration_string)s");

        var (_, stdout, _) = await RunToolAsync(searchPsi, ct, TimeSpan.FromMinutes(1));

        return stdout
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('\t'))
            .Where(parts => parts.Length >= 3 && !string.IsNullOrWhiteSpace(parts[0]))
            .Select(parts => (
                Id: parts[0].Trim(),
                Title: parts[1].Trim(),
                Uploader: parts[2].Trim(),
                Duration: parts.Length >= 4 ? parts[3].Trim() : ""
            ))
            .ToList();
    }

    private static int ScoreVideoCandidate(string songName, string title, string uploader, bool preferKorean)
    {
        int score = 0;
        if (preferKorean && uploader.Contains("명일방주", StringComparison.OrdinalIgnoreCase))
            score += 90;
        if (preferKorean && (title.Contains("[자막]", StringComparison.OrdinalIgnoreCase) || title.Contains("한국어", StringComparison.OrdinalIgnoreCase)))
            score += 35;
        if (OfficialUploaderHints.Any(h => uploader.Contains(h, StringComparison.OrdinalIgnoreCase)))
            score += 50;
        if (title.Contains(songName, StringComparison.OrdinalIgnoreCase))
            score += 30;
        if (title.Contains("Arknights", StringComparison.OrdinalIgnoreCase) || title.Contains("명일방주") || title.Contains("アークナイツ") || title.Contains("明日方舟"))
            score += 20;
        if (title.Contains("EP", StringComparison.OrdinalIgnoreCase))
            score += 15;
        if (title.Contains("Endfield", StringComparison.OrdinalIgnoreCase))
            score -= 25;
        if (title.Contains("1 Hour", StringComparison.OrdinalIgnoreCase) || title.Contains("1시간", StringComparison.OrdinalIgnoreCase))
            score -= 40;
        if (title.Contains("Instrumental", StringComparison.OrdinalIgnoreCase) && !songName.Contains("Instrumental", StringComparison.OrdinalIgnoreCase))
            score -= 20;
        if (title.Contains("Cover", StringComparison.OrdinalIgnoreCase) || title.Contains("Piano", StringComparison.OrdinalIgnoreCase))
            score -= 15;
        return score;
    }
}
