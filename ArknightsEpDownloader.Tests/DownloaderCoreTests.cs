using ArknightsEpDownloader.Models;
using ArknightsEpDownloader.Services;
using Xunit;

namespace ArknightsEpDownloader.Tests;

public sealed class DownloaderCoreTests
{
    [Theory]
    [InlineData("Your Star", "Your Star")]
    [InlineData("Song: A/B*C?", "Song_ A_B_C_")]
    [InlineData("  trailing... ", "trailing")]
    [InlineData("   ", "untitled")]
    [InlineData("CON", "_CON")]
    [InlineData("nul.ogg", "_nul.ogg")]
    [InlineData("CONIN$", "_CONIN$")]
    [InlineData("CONOUT$", "_CONOUT$")]
    [InlineData("CONIN$.ogg", "_CONIN$.ogg")]
    [InlineData("COM1 .txt", "_COM1 .txt")]
    public void SanitizeFileName_RemovesInvalidWindowsCharacters(string input, string expected)
    {
        Assert.Equal(expected, OggDownloadService.SanitizeFileName(input));
    }

    [Fact]
    public void MarkDuplicateNames_GivesEverySongItsOwnFile()
    {
        // 실제 목록에 있는 겹침: 같은 앨범의 두 곡, 서로 다른 앨범의 두 곡
        SongCatalogItem[] songs =
        [
            new() { Cid = "880398", Name = "意难平", AlbumName = "A" }, new() { Cid = "232226", Name = "意难平", AlbumName = "A" },
            new() { Cid = "125047", Name = "日常", AlbumName = "B" }, new() { Cid = "232255", Name = "日常", AlbumName = "C" },
        ];
        OggDownloadService.MarkDuplicateNames(songs);

        Assert.Equal(["意难平 (880398)", "意难平", "日常", "日常"], songs.Select(s => OggDownloadService.FileStem(s, groupByAlbumFolder: true)));
        Assert.Equal(["意难平 (880398)", "意难平", "日常", "日常 (232255)"], songs.Select(s => OggDownloadService.FileStem(s, groupByAlbumFolder: false)));
    }

    [Fact]
    public void SongCatalogItem_FormatsKindTagAndDisplayLine()
    {
        var ep = new SongCatalogItem { Name = "Your Star", AlbumName = "Your Star", IsOst = false };
        var ost = new SongCatalogItem { Name = "Main Theme", AlbumName = "Event OST", IsOst = true };

        Assert.Equal("EP", ep.KindTag);
        Assert.Equal("[EP] Your Star", ep.DisplayLine); // 곡명과 앨범명이 같으면 한 번만 보인다
        Assert.Equal("OST", ost.KindTag);
        Assert.Equal("[OST] Main Theme  —  Event OST", ost.DisplayLine);
    }

    [Fact]
    public async Task CancelledTool_IsKilledInsteadOfLeftRunning()
    {
        var marker = Path.Combine(Path.GetTempPath(), $"ark-tool-{Guid.NewGuid():N}.txt");
        var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var arg in new[] { "/c", "ping", "-n", "4", "127.0.0.1", ">nul", "&", "echo", "x", ">", marker }) psi.ArgumentList.Add(arg);

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => OggDownloadService.RunToolAsync(psi, cts.Token));
        await Task.Delay(4000);
        Assert.False(File.Exists(marker));
    }

    [Fact]
    public async Task TimedOutTool_ThrowsTimeoutAndIsKilled()
    {
        var marker = Path.Combine(Path.GetTempPath(), $"ark-timeout-{Guid.NewGuid():N}.txt");
        var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var arg in new[] { "/c", "ping", "-n", "4", "127.0.0.1", ">nul", "&", "echo", "x", ">", marker }) psi.ArgumentList.Add(arg);

        await Assert.ThrowsAsync<TimeoutException>(() =>
            OggDownloadService.RunToolAsync(psi, CancellationToken.None, TimeSpan.FromMilliseconds(300)));
        await Task.Delay(4000);
        Assert.False(File.Exists(marker));
    }

    [Fact]
    public async Task LyricsTranslator_ReturnsOriginalWhenNoTimedLines()
    {
        using var http = new HttpClient();
        var translator = new LyricsTranslatorService(http);
        var raw = "plain metadata without timestamps";

        var result = await translator.TranslateLrcToKoreanBilingualAsync(raw);
        Assert.Equal(raw, result);
    }
}
