using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Xml.Linq;
using Jellyfin.Api.Models.UserDtos;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Extensions.Json;
using MediaBrowser.Controller.Collections;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Querying;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Jellyfin.Server.Integration.Tests.Controllers;

public sealed class DownloadPipelineTests : IClassFixture<JellyfinApplicationFactory>
{
    private static readonly XNamespace Atom = "http://www.w3.org/2005/Atom";
    private static readonly byte[] SamplePayload = Encoding.UTF8.GetBytes("0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-jellyfin-download-test-payload");

    private readonly JellyfinApplicationFactory _factory;
    private readonly JsonSerializerOptions _jsonOptions = JsonDefaults.Options;
    private static string? _adminToken;

    public DownloadPipelineTests(JellyfinApplicationFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("movie", ".mkv", "video/x-matroska", "Sample Movie.mkv")]
    [InlineData("movie", ".mp4", "video/mp4", "Sample Video.mp4")]
    [InlineData("audio", ".mp3", "audio/mpeg", "Sample Track.mp3")]
    [InlineData("book", ".epub", "application/epub+zip", "Sample Book.epub")]
    [InlineData("book", ".pdf", "application/pdf", "Sample Doc.pdf")]
    [InlineData("book", ".cbz", "application/vnd.comicbook+zip", "Sample Comic.cbz")]
    [InlineData("book", ".cbr", "application/vnd.comicbook-rar", "Sample Manga.cbr")]
    public async Task GetDownload_AllMediaTypes_ReturnsExpectedHeadersRangeAndContent(
        string kind,
        string ext,
        string expectedMimeType,
        string fileName)
    {
        var ct = TestContext.Current.CancellationToken;
        var client = _factory.CreateClient();
        var token = _adminToken ??= await AuthHelper.CompleteStartupAsync(client);
        client.DefaultRequestHeaders.AddAuthHeader(token);

        var tempDir = Path.Combine(Path.GetTempPath(), $"jf-dl-int-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var filePath = Path.Combine(tempDir, fileName);
        await File.WriteAllBytesAsync(filePath, SamplePayload, ct);

        try
        {
            var item = CreateSeededItem(kind, Path.GetFileNameWithoutExtension(fileName), filePath);

            // HEAD check
            using var headRequest = new HttpRequestMessage(HttpMethod.Head, $"Items/{item.Id:N}/Download");
            using var headResponse = await client.SendAsync(headRequest, ct);
            Assert.Equal(HttpStatusCode.OK, headResponse.StatusCode);
            Assert.Equal(expectedMimeType, headResponse.Content.Headers.ContentType?.MediaType);
            Assert.Equal(SamplePayload.Length, headResponse.Content.Headers.ContentLength);
            Assert.Contains("bytes", headResponse.Headers.AcceptRanges);
            Assert.NotNull(headResponse.Headers.ETag);
            var headBody = await headResponse.Content.ReadAsByteArrayAsync(ct);
            Assert.Empty(headBody);

            var etag = headResponse.Headers.ETag!;
            var disposition = headResponse.Content.Headers.ContentDisposition;
            Assert.NotNull(disposition);
            Assert.Equal("attachment", disposition!.DispositionType);
            var headerFileName = disposition.FileNameStar ?? disposition.FileName?.Trim('"');
            Assert.NotNull(headerFileName);
            Assert.EndsWith(ext, headerFileName, StringComparison.OrdinalIgnoreCase);

            // Full GET check
            using var getResponse = await client.GetAsync($"Items/{item.Id:N}/Download", ct);
            Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
            Assert.Equal(expectedMimeType, getResponse.Content.Headers.ContentType?.MediaType);
            Assert.Equal(SamplePayload.Length, getResponse.Content.Headers.ContentLength);
            Assert.Equal(etag.Tag, getResponse.Headers.ETag?.Tag);
            var fullBytes = await getResponse.Content.ReadAsByteArrayAsync(ct);
            Assert.Equal(SamplePayload, fullBytes);

            // Range resume check (206 Partial Content)
            using var rangeRequest = new HttpRequestMessage(HttpMethod.Get, $"Items/{item.Id:N}/Download");
            rangeRequest.Headers.Range = new RangeHeaderValue(0, 15);
            rangeRequest.Headers.IfRange = new RangeConditionHeaderValue(etag);
            using var rangeResponse = await client.SendAsync(rangeRequest, ct);
            Assert.Equal(HttpStatusCode.PartialContent, rangeResponse.StatusCode);
            Assert.NotNull(rangeResponse.Content.Headers.ContentRange);
            Assert.Equal(0, rangeResponse.Content.Headers.ContentRange!.From);
            Assert.Equal(15, rangeResponse.Content.Headers.ContentRange.To);
            Assert.Equal(SamplePayload.Length, rangeResponse.Content.Headers.ContentRange.Length);
            var rangeBytes = await rangeResponse.Content.ReadAsByteArrayAsync(ct);
            Assert.Equal(SamplePayload[..16], rangeBytes);

            // Mismatched If-Range falls back to 200 full payload
            using var mismatchRequest = new HttpRequestMessage(HttpMethod.Get, $"Items/{item.Id:N}/Download");
            mismatchRequest.Headers.Range = new RangeHeaderValue(0, 15);
            mismatchRequest.Headers.IfRange = new RangeConditionHeaderValue(new EntityTagHeaderValue("\"stale-etag\""));
            using var mismatchResponse = await client.SendAsync(mismatchRequest, ct);
            Assert.Equal(HttpStatusCode.OK, mismatchResponse.StatusCode);
            var mismatchBytes = await mismatchResponse.Content.ReadAsByteArrayAsync(ct);
            Assert.Equal(SamplePayload, mismatchBytes);

            // DTO CanDownload reports true for allowed user
            var adminDto = await AuthHelper.GetUserDtoAsync(client);
            using var dtoResponse = await client.GetAsync($"Users/{adminDto.Id:N}/Items/{item.Id:N}?Fields=CanDownload", ct);
            Assert.Equal(HttpStatusCode.OK, dtoResponse.StatusCode);
            var itemDto = await dtoResponse.Content.ReadFromJsonAsync<BaseItemDto>(_jsonOptions, ct);
            Assert.NotNull(itemDto);
            Assert.True(itemDto!.CanDownload);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task GetDownload_DeniedAndAllowedPermissions_AndDefaultConfigToggle()
    {
        var ct = TestContext.Current.CancellationToken;
        var adminClient = _factory.CreateClient();
        var adminToken = _adminToken ??= await AuthHelper.CompleteStartupAsync(adminClient);
        adminClient.DefaultRequestHeaders.AddAuthHeader(adminToken);

        var configManager = _factory.Services.GetRequiredService<IServerConfigurationManager>();
        var userManager = _factory.Services.GetRequiredService<IUserManager>();
        var libraryManager = _factory.Services.GetRequiredService<ILibraryManager>();
        var collectionManager = _factory.Services.GetRequiredService<ICollectionManager>();

        var tempDir = Path.Combine(Path.GetTempPath(), $"jf-dl-perm-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var filePath = Path.Combine(tempDir, "RestrictedComic.cbz");
        await using (var archive = await ZipFile.OpenAsync(filePath, ZipArchiveMode.Create, ct))
        {
            var entry = archive.CreateEntry("001.txt");
            await using var entryStream = await entry.OpenAsync(ct);
            await entryStream.WriteAsync(SamplePayload, ct);
        }

        var expectedFileBytes = await File.ReadAllBytesAsync(filePath, ct);
        var originalDefault = configManager.Configuration.EnableContentDownloadingByDefault;
        try
        {
            var book = CreateSeededItem("book", "Restricted Comic", filePath);

            // Toggle server default off and verify newly created user inherits EnableContentDownloading = false
            configManager.Configuration.EnableContentDownloadingByDefault = false;
            var restrictedUserName = "nodl_" + Guid.NewGuid().ToString("N")[..8];
            var restrictedUser = await userManager.CreateUserAsync(restrictedUserName);
            Assert.False(restrictedUser.HasPermission(PermissionKind.EnableContentDownloading));

            using var setPasswordResponse = await adminClient.PostAsJsonAsync(
                $"Users/{restrictedUser.Id:N}/Password",
                new { NewPw = "TestPass123!" },
                _jsonOptions,
                ct);
            Assert.Equal(HttpStatusCode.NoContent, setPasswordResponse.StatusCode);

            var restrictedClient = _factory.CreateClient();
            using var authReq = new HttpRequestMessage(HttpMethod.Post, "/Users/AuthenticateByName");
            authReq.Headers.TryAddWithoutValidation(AuthHelper.AuthHeaderName, AuthHelper.DummyAuthHeader);
            authReq.Content = JsonContent.Create(
                new AuthenticateUserByName { Username = restrictedUserName, Pw = "TestPass123!" },
                options: _jsonOptions);
            using var authRes = await restrictedClient.SendAsync(authReq, ct);
            authRes.EnsureSuccessStatusCode();
            var authJson = await authRes.Content.ReadFromJsonAsync<JsonElement>(_jsonOptions, ct);
            var restrictedToken = authJson.GetProperty("AccessToken").GetString()!;
            restrictedClient.DefaultRequestHeaders.AddAuthHeader(restrictedToken);

            // DTO CanDownload reports false for denied user
            using var deniedDtoRes = await restrictedClient.GetAsync($"Users/{restrictedUser.Id:N}/Items/{book.Id:N}?Fields=CanDownload", ct);
            Assert.Equal(HttpStatusCode.OK, deniedDtoRes.StatusCode);
            var deniedDto = await deniedDtoRes.Content.ReadFromJsonAsync<BaseItemDto>(_jsonOptions, ct);
            Assert.NotNull(deniedDto);
            Assert.False(deniedDto!.CanDownload);

            // Download denied -> 403 Forbidden
            using var deniedResponse = await restrictedClient.GetAsync($"Items/{book.Id:N}/Download", ct);
            Assert.Equal(HttpStatusCode.Forbidden, deniedResponse.StatusCode);

            // OPDS books feed omits acquisition link when user cannot download
            using var opdsDeniedRes = await restrictedClient.GetAsync("opds/books", ct);
            Assert.Equal(HttpStatusCode.OK, opdsDeniedRes.StatusCode);
            var deniedXml = await opdsDeniedRes.Content.ReadAsStringAsync(ct);
            var opdsDeniedDoc = XDocument.Parse(deniedXml);
            var deniedEntry = opdsDeniedDoc.Descendants(Atom + "entry")
                .FirstOrDefault(e => (string?)e.Element(Atom + "id") == $"urn:jellyfin:item:{book.Id:N}");
            if (deniedEntry is not null)
            {
                Assert.DoesNotContain(
                    deniedEntry.Elements(Atom + "link"),
                    l => (string?)l.Attribute("rel") == "http://opds-spec.org/acquisition");
            }

            // OPDS collections navigation feed is valid Atom XML and reachable with auth
            using var opdsCollectionsRes = await adminClient.GetAsync("opds/collections", ct);
            Assert.Equal(HttpStatusCode.OK, opdsCollectionsRes.StatusCode);
            Assert.Equal("application/atom+xml", opdsCollectionsRes.Content.Headers.ContentType?.MediaType);
            var collectionsDoc = XDocument.Parse(await opdsCollectionsRes.Content.ReadAsStringAsync(ct));
            Assert.Equal("Collections", (string?)collectionsDoc.Root?.Element(Atom + "title"));

            // Admin root OPDS feed links to /opds/collections
            using var opdsRootRes = await adminClient.GetAsync("opds", ct);
            Assert.Equal(HttpStatusCode.OK, opdsRootRes.StatusCode);
            var rootXml = await opdsRootRes.Content.ReadAsStringAsync(ct);
            Assert.Contains("/opds/collections", rootXml, StringComparison.Ordinal);

            // Admin download succeeds with accurate file length & MIME type
            using var allowedRes = await adminClient.GetAsync($"Items/{book.Id:N}/Download", ct);
            Assert.Equal(HttpStatusCode.OK, allowedRes.StatusCode);
            Assert.Equal("application/vnd.comicbook+zip", allowedRes.Content.Headers.ContentType?.MediaType);
            Assert.Equal(expectedFileBytes.Length, allowedRes.Content.Headers.ContentLength);
            var downloadedBytes = await allowedRes.Content.ReadAsByteArrayAsync(ct);
            Assert.Equal(expectedFileBytes, downloadedBytes);

            // Re-enable default and verify subsequent users inherit EnableContentDownloading = true
            configManager.Configuration.EnableContentDownloadingByDefault = true;
            var allowedUser = await userManager.CreateUserAsync("dlok_" + Guid.NewGuid().ToString("N")[..8]);
            Assert.True(allowedUser.HasPermission(PermissionKind.EnableContentDownloading));

            // Suppress unused-var warning on collectionManager while keeping DI resolution tested
            Assert.NotNull(collectionManager);
            Assert.NotNull(libraryManager);
        }
        finally
        {
            configManager.Configuration.EnableContentDownloadingByDefault = originalDefault;
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private BaseItem CreateSeededItem(string kind, string name, string filePath, Folder? parentFolder = null)
    {
        var libraryManager = _factory.Services.GetRequiredService<ILibraryManager>();
        var parent = parentFolder ?? libraryManager.RootFolder;
        BaseItem item = kind switch
        {
            "movie" => new Movie(),
            "audio" => new Audio(),
            "book" => new Book(),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        item.Id = Guid.NewGuid();
        item.Name = name;
        item.Path = filePath;
        item.ParentId = parent.Id;
        item.SetParent(parent);
        libraryManager.CreateItem(item, parent);
        return item;
    }
}
