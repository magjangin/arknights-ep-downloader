using Avalonia;
using ArknightsEpDownloader.Models;
using ArknightsEpDownloader.Services;

namespace ArknightsEpDownloader;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length > 0 && args[0].Equals("--verify", StringComparison.OrdinalIgnoreCase))
        {
            return RunVerify(args).GetAwaiter().GetResult();
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    private static async Task<int> RunVerify(string[] args)
    {
        var outDir = args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "arknights_ep_verify");
        var query = args.Length > 2 ? args[2] : "";

        using var api = new MsrApiClient();
        var catalog = await api.FetchCatalogAsync();
        var epCount = catalog.Count(x => !x.IsOst);
        var ostCount = catalog.Count(x => x.IsOst);
        Console.WriteLine($"Catalog loaded: total={catalog.Count} (EP={epCount}, OST={ostCount})");

        var target = string.IsNullOrWhiteSpace(query)
            ? catalog.FirstOrDefault(x => !x.IsOst && !x.IsInstrumental) ?? catalog.First()
            : catalog.FirstOrDefault(x => x.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || x.AlbumName.Contains(query, StringComparison.OrdinalIgnoreCase)) ?? catalog.First();

        Console.WriteLine($"Testing OGG download: [{target.KindTag}] {target.Name} ({target.AlbumName})");
        var downloader = new OggDownloadService(api);
        var res = await downloader.DownloadAsOggAsync(
            target,
            new DownloadOptions
            {
                OutputDirectory = outDir,
                SaveCover = true,
                SaveLyrics = true,
                GroupByAlbumFolder = true,
                SkipExisting = false,
                OggQuality = 6
            },
            Console.WriteLine);

        Console.WriteLine($"Result: Success={res.Success}, Output={res.OutputPath}, Msg={res.Message}");
        return res.Success ? 0 : 1;
    }
}
