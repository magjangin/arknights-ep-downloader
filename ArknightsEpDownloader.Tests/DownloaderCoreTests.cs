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
    public void SanitizeFileName_RemovesInvalidWindowsCharacters(string input, string expected)
    {
        Assert.Equal(expected, OggDownloadService.SanitizeFileName(input));
    }

    [Fact]
    public void SongCatalogItem_FormatsKindTagAndDisplayLine()
    {
        var ep = new SongCatalogItem { Name = "Your Star", AlbumName = "Your Star", IsOst = false };
        var ost = new SongCatalogItem { Name = "Main Theme", AlbumName = "Event OST", IsOst = true };

        Assert.Equal("EP", ep.KindTag);
        Assert.Equal("[EP] Your Star  —  Your Star", ep.DisplayLine);
        Assert.Equal("OST", ost.KindTag);
        Assert.Equal("[OST] Main Theme  —  Event OST", ost.DisplayLine);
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
