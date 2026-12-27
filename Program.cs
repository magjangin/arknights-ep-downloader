using Avalonia;
using ArknightsEpDownloader.Models;
using ArknightsEpDownloader.Services;

namespace ArknightsEpDownloader;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length > 0 && (args[0].Equals("--verify", StringComparison.OrdinalIgnoreCase) ||
                                args[0].Equals("--verify-video", StringComparison.OrdinalIgnoreCase)))
        {
            return RunVerify(args, videoOnly: args[0].Equals("--verify-video", StringComparison.OrdinalIgnoreCase))
                .GetAwaiter().GetResult();
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    private static async Task<int> RunVerify(string[] args, bool videoOnly = false)
    {
        var outDir = args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "arknights_ep_verify");
        var query = args.Length > 2 ? args[2] : "";

        using var api = new MsrApiClient();
        var catalog = await api.FetchCatalogAsync();
        var epCount = catalog.Count(x => !x.IsOst);
        var ostCount = catalog.Count(x => x.IsOst);
        Console.WriteLine($"Catalog loaded: total={catalog.Count} (EP={epCount}, OST={ostCount})");

        SongCatalogItem target;
        if (string.IsNullOrWhiteSpace(query))
        {
            target = catalog.FirstOrDefault(x => !x.IsOst && !x.IsInstrumental) ?? catalog.First();
        }
        else
        {
            var matches = catalog.Where(x =>
                x.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                x.AlbumName.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
            target = matches.FirstOrDefault(x => !x.IsInstrumental && x.Name.Equals(query, StringComparison.OrdinalIgnoreCase))
                  ?? matches.FirstOrDefault(x => !x.IsInstrumental)
                  ?? matches.FirstOrDefault()
                  ?? catalog.First();
        }

        var downloader = new OggDownloadService(api);
        var opts = new DownloadOptions
        {
            OutputDirectory = outDir,
            SaveCover = true,
            SaveLyrics = true,
            TranslateLyricsToKorean = true,
            DownloadVideo = videoOnly,
            PreferKoreanVideo = true,
            GroupByAlbumFolder = true,
            SkipExisting = false,
            OggQuality = 6
        };

        if (videoOnly)
        {
            Console.WriteLine($"Testing KR EP Video + Korean Lyrics: [{target.KindTag}] {target.Name} ({target.AlbumName})");
            var detail = await api.FetchSongDetailAsync(target.Cid);
            if (!string.IsNullOrWhiteSpace(detail?.LyricUrl))
            {
                var safeAlbum = OggDownloadService.SanitizeFileName(target.AlbumName);
                var safeSong = OggDownloadService.FileStem(target, opts.GroupByAlbumFolder);
                var tDir = Path.Combine(outDir, safeAlbum);
                Directory.CreateDirectory(tDir);
                await downloader.SaveLyricsFilesAsync(tDir, safeSong, detail.LyricUrl, opts, Console.WriteLine);
            }
            var res = await downloader.DownloadEpVideoAsync(target, detail, opts, Console.WriteLine);
            Console.WriteLine($"Result: Success={res.Success}, Output={res.OutputPath}, Msg={res.Message}");
            return res.Success ? 0 : 1;
        }
        else
        {
            Console.WriteLine($"Testing OGG download: [{target.KindTag}] {target.Name} ({target.AlbumName})");
            var res = await downloader.DownloadAsOggAsync(target, opts, Console.WriteLine);
            Console.WriteLine($"Result: Success={res.Success}, Output={res.OutputPath}, Msg={res.Message}");
            return res.Success ? 0 : 1;
        }
    }
}
