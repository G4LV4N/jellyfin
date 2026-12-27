using System;
using System.IO;
using Jellyfin.Api.Helpers;
using Xunit;

namespace Jellyfin.Api.Tests.Helpers;

public class DownloadResponseHelperTests
{
    [Theory]
    [InlineData("/library/Movies/My Movie (2024).mkv", "My Movie", "video/x-matroska", "My Movie (2024).mkv")]
    [InlineData("/library/Comics/Bad:\"Name*<>?|Test\r\n.cbz", "Bad Name", "application/vnd.comicbook+zip", "BadNameTest.cbz")]
    [InlineData("/library/Books/Dune", "Dune", "application/epub+zip", "Dune.epub")]
    [InlineData("/library/Audio/Track 01", "Track 01", "audio/mpeg", "Track 01.mp3")]
    [InlineData("/library/Books/Manga Vol. 1.CBR", "Manga", "application/vnd.comicbook-rar", "Manga Vol. 1.cbr")]
    [InlineData(null, "Fallback:Book?", "application/pdf", "FallbackBook.pdf")]
    [InlineData(null, null, "application/octet-stream", "download.bin")]
    public void SanitizeDownloadFileName_ReturnsSafeNameWithExpectedExtension(
        string? itemPath,
        string? fallbackName,
        string mimeType,
        string expected)
    {
        var actual = DownloadResponseHelper.SanitizeDownloadFileName(itemPath, fallbackName, mimeType);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void SanitizeDownloadFileName_TruncatesLongNameWhilePreservingExtension()
    {
        var longName = new string('a', 250) + ".cbz";
        var actual = DownloadResponseHelper.SanitizeDownloadFileName("/comics/" + longName, "Comic", "application/vnd.comicbook+zip");

        Assert.EndsWith(".cbz", actual, StringComparison.Ordinal);
        Assert.True(actual.Length <= 200);
    }

    [Fact]
    public void CreateFileETag_IsDeterministicForSameFileMetadata()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"jf-etag-{Guid.NewGuid():N}.bin");
        try
        {
            File.WriteAllBytes(tempFile, [1, 2, 3, 4, 5]);
            var info1 = new FileInfo(tempFile);
            var info2 = new FileInfo(tempFile);

            var tag1 = DownloadResponseHelper.CreateFileETag(info1);
            var tag2 = DownloadResponseHelper.CreateFileETag(info2);

            Assert.False(tag1.IsWeak);
            Assert.Equal(tag1.Tag, tag2.Tag);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }
}
