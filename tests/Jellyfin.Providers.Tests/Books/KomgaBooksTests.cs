using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using Jellyfin.Data.Enums;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Books;
using MediaBrowser.Controller.Drawing;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Providers.Books;
using MediaBrowser.Providers.Books.ComicInfo;
using MediaBrowser.Providers.Books.Mylar;
using MediaBrowser.Providers.Books.OpenPackagingFormat;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Providers.Tests.Books;

public sealed class KomgaBooksTests : IDisposable
{
    // Minimal 1x1 valid PNG
    private static readonly byte[] TinyPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    private readonly string _tempDir;
    private readonly BookArchiveService _archiveService;

    public KomgaBooksTests()
    {
        _tempDir = Path.Join(Path.GetTempPath(), "jellyfin-komga-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);

        var appPaths = new Mock<IApplicationPaths>();
        appPaths.SetupGet(x => x.CachePath).Returns(Path.Join(_tempDir, "cache"));
        appPaths.SetupGet(x => x.DataPath).Returns(Path.Join(_tempDir, "data"));
        appPaths.SetupGet(x => x.TempDirectory).Returns(Path.Join(_tempDir, "temp"));

        var imageProcessor = new Mock<IImageProcessor>();
        imageProcessor.Setup(x => x.GetImageDimensions(It.IsAny<string>())).Returns(new MediaBrowser.Model.Drawing.ImageDimensions(1, 1));

        _archiveService = new BookArchiveService(appPaths.Object, imageProcessor.Object, NullLogger<BookArchiveService>.Instance);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void ComicInfoReader_ParsesMangaRtlDecimalChapterAndExtendedFields()
    {
        const string xmlText = """
            <ComicInfo>
              <Title>The Silent Blade</Title>
              <Series>Samurai Dusk</Series>
              <AlternateSeries>侍の夕暮れ</AlternateSeries>
              <Number>12.5</Number>
              <Volume>3</Volume>
              <Count>24</Count>
              <Summary>An extra side chapter.</Summary>
              <Year>2024</Year>
              <Publisher>Kodansha</Publisher>
              <Imprint>Afternoon</Imprint>
              <Genre>Action, Historical</Genre>
              <Tags>seinen, swordplay</Tags>
              <StoryArc>Kyoto Arc</StoryArc>
              <StoryArcNumber>2</StoryArcNumber>
              <AgeRating>Mature 17+</AgeRating>
              <Manga>YesAndRightToLeft</Manga>
              <LanguageISO>not-a-valid-culture-zzz</LanguageISO>
              <GTIN>9781234567890</GTIN>
              <Web>https://comicvine.gamespot.com/issue/4000-987654/</Web>
              <Writer>Taro Author</Writer>
              <Editor>Hanako Editor</Editor>
              <Translator>Kenji Translator</Translator>
            </ComicInfo>
            """;

        var doc = XDocument.Parse(xmlText);
        var book = ComicInfoReader.ReadComicBookMetadata(doc, out var extended);

        Assert.NotNull(book);
        Assert.Equal("The Silent Blade", book!.Name);
        Assert.Equal("Samurai Dusk", book.SeriesName);
        Assert.Equal("侍の夕暮れ", book.OriginalTitle);
        Assert.Equal(12, book.IndexNumber);
        Assert.Equal(3, book.ParentIndexNumber);
        Assert.Equal(2024, book.ProductionYear);
        Assert.Equal(new DateTime(2024, 1, 1), book.PremiereDate);
        Assert.Equal("Mature 17+", book.OfficialRating);
        Assert.Contains("Kodansha", book.Studios);
        Assert.Contains("Afternoon", book.Studios);
        Assert.Contains("Action", book.Genres);
        Assert.Contains("Historical", book.Genres);
        Assert.Contains("seinen", book.Tags);
        Assert.Contains("arc:Kyoto Arc", book.Tags);
        Assert.Equal("9781234567890", book.ProviderIds["ISBN"]);
        Assert.Equal("987654", book.ProviderIds["ComicVine"]);

        Assert.True(extended.IsManga);
        Assert.Equal(BookReadingDirection.RightToLeft, extended.ReadingDirection);
        Assert.Equal("12.5", extended.NumberText);
        Assert.Equal(12.5m, extended.DecimalNumber);
        Assert.Equal(3, extended.Volume);
        Assert.Equal(24, extended.Count);
        Assert.Equal("Afternoon", extended.Imprint);
        Assert.Equal("Kyoto Arc", extended.StoryArc);
        Assert.Equal("2", extended.StoryArcNumber);
        Assert.Equal("9781234567890", extended.Isbn);

        var result = new MetadataResult<Book> { Item = book, HasMetadata = true };
        ComicInfoReader.ReadPeopleMetadata(doc, result);
        ComicInfoReader.ReadCultureInfoInto(doc, "ComicInfo/LanguageISO", c => result.ResultLanguage = c.TwoLetterISOLanguageName);

        Assert.Contains(result.People, p => p.Name == "Taro Author" && p.Type == PersonKind.Author);
        Assert.Contains(result.People, p => p.Name == "Hanako Editor" && p.Type == PersonKind.Editor);
        Assert.Contains(result.People, p => p.Name == "Kenji Translator" && p.Type == PersonKind.Translator);
        Assert.Null(result.ResultLanguage);
    }

    [Fact]
    public async Task BookArchiveService_SyntheticCbz_UsesNaturalSortSkipsJunkAndExtractsCoverAndXml()
    {
        var cbzPath = CreateSyntheticCbz("sample.cbz");
        var book = new Book { Id = Guid.NewGuid(), Path = cbzPath, Name = "Sample Comic" };
        var ct = TestContext.Current.CancellationToken;

        var count = await _archiveService.GetAccuratePageCountAsync(cbzPath, ct);
        Assert.Equal(3, count); // Excludes ComicInfo.xml, Thumbs.db, .DS_Store, __MACOSX/page.png

        var pages = await _archiveService.GetPagesAsync(book, ct);
        Assert.NotNull(pages);
        Assert.Equal(3, pages!.PageCount);
        Assert.Equal(["page1.png", "page2.png", "page10.png"], pages.Pages.Select(p => p.FileName).ToArray());

        var page = await _archiveService.GetPageImageAsync(book, 1, null, null, ct);
        Assert.NotNull(page);
        Assert.True(File.Exists(page!.Value.FilePath));
        Assert.Equal("image/png", page.Value.ContentType);

        var cover = await _archiveService.ExtractCoverAsync(book, ct);
        Assert.NotNull(cover);
        await using (cover!.Value.Stream)
        {
            Assert.True(cover.Value.Stream.Length > 0);
        }

        using var xmlStream = await _archiveService.ReadInternalEntryAsync(cbzPath, "ComicInfo.xml", ct);
        Assert.NotNull(xmlStream);
        var doc = XDocument.Load(xmlStream!);
        Assert.Equal("Manga Test", doc.Root?.Element("Series")?.Value);
    }

    [Fact]
    public void OpfReader_SyntheticEpub_ParsesEpub3SeriesIsbnAndCover()
    {
        const string opfXml = """
            <?xml version="1.0" encoding="utf-8"?>
            <package xmlns="http://www.idpf.org/2007/opf" version="3.0" unique-identifier="uid">
              <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
                <dc:title>Book of Signals</dc:title>
                <dc:description>A synthetic EPUB test.</dc:description>
                <dc:publisher>Indie Press</dc:publisher>
                <dc:language>en</dc:language>
                <dc:identifier id="uid">urn:isbn:9780000000001</dc:identifier>
                <meta property="belongs-to-collection">Signals Saga</meta>
                <meta property="group-position">4</meta>
              </metadata>
              <manifest>
                <item id="my-cover-image" href="images/cover.jpg" media-type="image/jpeg" />
              </manifest>
            </package>
            """;

        var doc = new XmlDocument();
        doc.LoadXml(opfXml);
        var reader = new OpfReader<EpubProvider>(doc, NullLogger<EpubProvider>.Instance);

        var cover = reader.ReadCoverPath("OEBPS");
        Assert.NotNull(cover);
        Assert.Equal("image/jpeg", cover!.Value.MimeType);
        Assert.Equal("OEBPS/images/cover.jpg", cover.Value.Path.Replace('\\', '/'));

        var meta = reader.ReadOpfData(TestContext.Current.CancellationToken);
        Assert.Equal("Book of Signals", meta.Item.Name);
        Assert.Equal("Signals Saga", meta.Item.SeriesName);
        Assert.Equal(4, meta.Item.IndexNumber);
        Assert.Equal("9780000000001", meta.Item.ProviderIds["ISBN"]);
    }

    [Fact]
    public void MylarSeriesJsonReader_ParsesWrappedAndFlatSchemas()
    {
        const string wrapped = """
            {
              "metadata": {
                "name": "Invincible",
                "publisher": "Image Comics",
                "imprint": "Skybound",
                "year": 2003,
                "total_issues": 144,
                "status": "Ended",
                "comicid": "12345"
              }
            }
            """;

        var book = MylarSeriesJsonReader.Parse(wrapped, out var ext);
        Assert.NotNull(book);
        Assert.Equal("Invincible", book!.SeriesName);
        Assert.Equal(2003, book.ProductionYear);
        Assert.Equal("12345", book.ProviderIds["ComicVine"]);
        Assert.Equal(144, ext.Count);
        Assert.Equal("Skybound", ext.Imprint);
        Assert.Equal("Ended", ext.SeriesStatus);
    }

    [Theory]
    [InlineData("../evil.png", false)]
    [InlineData("sub/../../evil.png", false)]
    [InlineData("/etc/passwd", false)]
    [InlineData("C:\\Windows\\system32\\cmd.exe", false)]
    [InlineData("chapter01/page01.png", true)]
    public void BookArchiveSafety_RejectsZipSlipTraversal(string key, bool expectedSafe)
    {
        Assert.Equal(expectedSafe, BookArchiveSafety.IsSafeEntryKey(key));
    }

    [Fact]
    public async Task BookArchiveSafety_CopyStreamWithLimitAsync_RejectsOversizedPayload()
    {
        using var src = new MemoryStream(new byte[1024]);
        using var dst = new MemoryStream();
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            BookArchiveSafety.CopyStreamWithLimitAsync(src, dst, maxBytes: 512, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void NaturalSortComparer_OrdersDecimalChaptersAndMultiDigitVolumesNaturally()
    {
        string[] inputs = ["Ch 13", "Ch 2", "Ch 12.5", "Ch 10", "Ch 12", "Ch 1"];
        var sorted = inputs.OrderBy(s => s, NaturalSortComparer.Instance).ToArray();
        Assert.Equal(["Ch 1", "Ch 2", "Ch 10", "Ch 12", "Ch 12.5", "Ch 13"], sorted);
    }

    private string CreateSyntheticCbz(string fileName)
    {
        var path = Path.Join(_tempDir, fileName);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);

        WriteZipEntry(zip, "page10.png", TinyPng);
        WriteZipEntry(zip, "page2.png", TinyPng);
        WriteZipEntry(zip, "page1.png", TinyPng);
        WriteZipEntry(zip, "__MACOSX/._page1.png", TinyPng);
        WriteZipEntry(zip, ".DS_Store", Encoding.UTF8.GetBytes("junk"));
        WriteZipEntry(zip, "Thumbs.db", Encoding.UTF8.GetBytes("junk"));
        WriteZipEntry(zip, "ComicInfo.xml", Encoding.UTF8.GetBytes("<ComicInfo><Series>Manga Test</Series><Manga>YesAndRightToLeft</Manga></ComicInfo>"));

        return path;
    }

    private static void WriteZipEntry(ZipArchive zip, string name, byte[] data)
    {
        var entry = zip.CreateEntry(name);
        using var stream = entry.Open();
        stream.Write(data, 0, data.Length);
    }
}
