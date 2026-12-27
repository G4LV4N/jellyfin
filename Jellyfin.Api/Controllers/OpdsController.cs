using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using Jellyfin.Api.Extensions;
using Jellyfin.Api.Helpers;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Controller.Books;
using MediaBrowser.Controller.Collections;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Api.Controllers;

/// <summary>
/// Read-only OPDS 1.2 Atom XML catalog (with OPDS-PSE page streaming links) for mobile comic, manga,
/// and ebook readers. Authenticates via standard Jellyfin tokens/API keys OR HTTP Basic Auth backed by
/// <see cref="IUserManager.AuthenticateUser"/>.
/// </summary>
[Route("opds")]
[AllowAnonymous]
public sealed class OpdsController : BaseJellyfinApiController
{
    private const string AtomContentType = "application/atom+xml;profile=opds-catalog;charset=utf-8";

    private static readonly XNamespace Atom = "http://www.w3.org/2005/Atom";
    private static readonly XNamespace OpdsNs = "http://opds-spec.org/2010/catalog";
    private static readonly XNamespace PseNs = "http://vaemendis.net/opds-pse/ns";
    private static readonly XNamespace DcTerms = "http://purl.org/dc/terms/";

    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;
    private readonly IUserDataManager _userDataManager;
    private readonly ICollectionManager _collectionManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="OpdsController"/> class.
    /// </summary>
    /// <param name="libraryManager">Library manager.</param>
    /// <param name="userManager">User manager.</param>
    /// <param name="userDataManager">User data manager.</param>
    /// <param name="collectionManager">Collection manager.</param>
    public OpdsController(
        ILibraryManager libraryManager,
        IUserManager userManager,
        IUserDataManager userDataManager,
        ICollectionManager collectionManager)
    {
        _libraryManager = libraryManager;
        _userManager = userManager;
        _userDataManager = userDataManager;
        _collectionManager = collectionManager;
    }

    /// <summary>
    /// Root OPDS navigation catalog.
    /// </summary>
    /// <returns>OPDS Atom XML feed.</returns>
    [HttpGet("")]
    [Produces(AtomContentType)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetRootFeed()
    {
        var (authenticated, _) = await AuthenticateAsync().ConfigureAwait(false);
        if (!authenticated)
        {
            return ChallengeBasic();
        }

        var feed = CreateFeed("urn:jellyfin:opds:root", "Jellyfin Books & Comics", "/opds");
        feed.Add(CreateNavEntry("urn:jellyfin:opds:books", "All Books & Comics", "Browse all accessible books, comics, and manga.", "/opds/books"));
        feed.Add(CreateNavEntry("urn:jellyfin:opds:series", "Series", "Browse series grouped with natural numeric sorting and progress.", "/opds/series"));
        feed.Add(CreateNavEntry("urn:jellyfin:opds:collections", "Collections", "Browse collections containing books, comics, and manga.", "/opds/collections"));
        feed.Add(CreateNavEntry("urn:jellyfin:opds:continue", "Continue Reading", "Resume in-progress books, comics, and manga.", "/opds/continue"));

        return XmlResult(feed);
    }

    /// <summary>
    /// Acquisition feed listing all accessible books, comics, and manga.
    /// </summary>
    /// <returns>OPDS Atom XML feed.</returns>
    [HttpGet("books")]
    [Produces(AtomContentType)]
    public async Task<IActionResult> GetBooksFeed()
    {
        var (authenticated, user) = await AuthenticateAsync().ConfigureAwait(false);
        if (!authenticated)
        {
            return ChallengeBasic();
        }

        var books = GetAccessibleBooks(user)
            .OrderBy(b => b.SeriesName ?? b.Name, NaturalSortComparer.Instance)
            .ThenBy(b => b.ParentIndexNumber ?? int.MaxValue)
            .ThenBy(b => b.IndexNumber ?? int.MaxValue)
            .ThenBy(b => b.Name, NaturalSortComparer.Instance)
            .ToList();

        var feed = CreateFeed("urn:jellyfin:opds:books", "All Books & Comics", "/opds/books");
        foreach (var book in books)
        {
            feed.Add(CreateBookEntry(book, user));
        }

        return XmlResult(feed);
    }

    /// <summary>
    /// Navigation feed listing all book/comic series with item counts and completion percentages.
    /// </summary>
    /// <returns>OPDS Atom XML feed.</returns>
    [HttpGet("series")]
    [Produces(AtomContentType)]
    public async Task<IActionResult> GetSeriesFeed()
    {
        var (authenticated, user) = await AuthenticateAsync().ConfigureAwait(false);
        if (!authenticated)
        {
            return ChallengeBasic();
        }

        var summaries = BookSeriesHelper.BuildSeriesSummaries(GetAccessibleBooks(user), user, _userDataManager);
        var feed = CreateFeed("urn:jellyfin:opds:series", "Series", "/opds/series");

        foreach (var summary in summaries)
        {
            var encoded = Uri.EscapeDataString(summary.SeriesName);
            var desc = $"{summary.TotalCount} item(s) • {summary.ReadCount} read ({summary.PercentComplete:0.#}%)";
            feed.Add(CreateNavEntry($"urn:jellyfin:opds:series:{encoded}", summary.SeriesName, desc, $"/opds/series/{encoded}"));
        }

        return XmlResult(feed);
    }

    /// <summary>
    /// Acquisition feed for a single series in natural volume/decimal-chapter order.
    /// </summary>
    /// <param name="seriesName">Series name.</param>
    /// <returns>OPDS Atom XML feed.</returns>
    [HttpGet("series/{seriesName}")]
    [Produces(AtomContentType)]
    public async Task<IActionResult> GetSeriesItemsFeed(string seriesName)
    {
        var (authenticated, user) = await AuthenticateAsync().ConfigureAwait(false);
        if (!authenticated)
        {
            return ChallengeBasic();
        }

        var books = GetAccessibleBooks(user);
        var match = BookSeriesHelper.BuildSeriesSummaries(books, user, _userDataManager)
            .FirstOrDefault(s => string.Equals(s.SeriesName, seriesName, StringComparison.OrdinalIgnoreCase));

        if (match is null)
        {
            return NotFound();
        }

        var byId = books.ToDictionary(b => b.Id);
        var encoded = Uri.EscapeDataString(match.SeriesName);
        var feed = CreateFeed($"urn:jellyfin:opds:series:{encoded}", match.SeriesName, $"/opds/series/{encoded}");

        foreach (var itemInfo in match.Items)
        {
            if (byId.TryGetValue(itemInfo.Id, out var book))
            {
                feed.Add(CreateBookEntry(book, user));
            }
        }

        return XmlResult(feed);
    }

    /// <summary>
    /// Navigation feed listing all accessible collections that contain books, comics, or manga.
    /// </summary>
    /// <returns>OPDS Atom XML feed.</returns>
    [HttpGet("collections")]
    [Produces(AtomContentType)]
    public async Task<IActionResult> GetCollectionsFeed()
    {
        var (authenticated, user) = await AuthenticateAsync().ConfigureAwait(false);
        if (!authenticated)
        {
            return ChallengeBasic();
        }

        var collectionsFolder = await _collectionManager.GetCollectionsFolder(false).ConfigureAwait(false);
        var boxSets = collectionsFolder is null
            ? _libraryManager.GetItemList(new InternalItemsQuery(user)
            {
                IncludeItemTypes = [BaseItemKind.BoxSet],
                Recursive = true
            }).OfType<BoxSet>()
                .OrderBy(c => c.SortName ?? c.Name, NaturalSortComparer.Instance)
                .ToList()
            : (user is null
                ? collectionsFolder.RecursiveChildren
                : collectionsFolder.GetChildren(user, true, null))
                .OfType<BoxSet>()
                .OrderBy(c => c.SortName ?? c.Name, NaturalSortComparer.Instance)
                .ToList();

        var feed = CreateFeed("urn:jellyfin:opds:collections", "Collections", "/opds/collections");
        foreach (var boxSet in boxSets)
        {
            var bookCount = GetCollectionBooks(boxSet, user).Count;
            if (bookCount == 0)
            {
                continue;
            }

            var desc = $"{bookCount} book/comic item(s)";
            feed.Add(CreateNavEntry(
                $"urn:jellyfin:opds:collection:{boxSet.Id:N}",
                boxSet.Name ?? string.Empty,
                desc,
                $"/opds/collections/{boxSet.Id:N}"));
        }

        return XmlResult(feed);
    }

    /// <summary>
    /// Acquisition feed listing books, comics, and manga inside a single collection.
    /// </summary>
    /// <param name="collectionId">Collection (BoxSet) item id.</param>
    /// <returns>OPDS Atom XML feed.</returns>
    [HttpGet("collections/{collectionId:guid}")]
    [Produces(AtomContentType)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetCollectionItemsFeed(Guid collectionId)
    {
        var (authenticated, user) = await AuthenticateAsync().ConfigureAwait(false);
        if (!authenticated)
        {
            return ChallengeBasic();
        }

        var boxSet = _libraryManager.GetItemById<BoxSet>(collectionId, user);
        if (boxSet is null)
        {
            return NotFound();
        }

        var feed = CreateFeed(
            $"urn:jellyfin:opds:collection:{boxSet.Id:N}",
            boxSet.Name ?? string.Empty,
            $"/opds/collections/{boxSet.Id:N}");

        foreach (var book in GetCollectionBooks(boxSet, user))
        {
            feed.Add(CreateBookEntry(book, user));
        }

        return XmlResult(feed);
    }

    /// <summary>
    /// Acquisition feed of in-progress books and comics.
    /// </summary>
    /// <returns>OPDS Atom XML feed.</returns>
    [HttpGet("continue")]
    [Produces(AtomContentType)]
    public async Task<IActionResult> GetContinueReadingFeed()
    {
        var (authenticated, user) = await AuthenticateAsync().ConfigureAwait(false);
        if (!authenticated)
        {
            return ChallengeBasic();
        }

        var books = GetAccessibleBooks(user)
            .Where(b =>
            {
                if (user is null)
                {
                    return false;
                }

                var data = _userDataManager.GetUserData(user, b);
                return data is not null && !data.Played && data.PlaybackPositionTicks > 0;
            })
            .ToList();

        var feed = CreateFeed("urn:jellyfin:opds:continue", "Continue Reading", "/opds/continue");
        foreach (var book in books)
        {
            feed.Add(CreateBookEntry(book, user));
        }

        return XmlResult(feed);
    }

    /// <summary>
    /// Searches accessible books, comics, and manga by title or series name.
    /// </summary>
    /// <param name="q">Search query string.</param>
    /// <returns>OPDS Atom XML feed.</returns>
    [HttpGet("search")]
    [Produces(AtomContentType)]
    public async Task<IActionResult> Search([FromQuery] string? q)
    {
        var (authenticated, user) = await AuthenticateAsync().ConfigureAwait(false);
        if (!authenticated)
        {
            return ChallengeBasic();
        }

        var query = q?.Trim() ?? string.Empty;
        var books = GetAccessibleBooks(user)
            .Where(b => string.IsNullOrEmpty(query)
                || (b.Name?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
                || (b.SeriesName?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
            .ToList();

        var feed = CreateFeed($"urn:jellyfin:opds:search:{Uri.EscapeDataString(query)}", $"Search: {query}", $"/opds/search?q={Uri.EscapeDataString(query)}");
        foreach (var book in books)
        {
            feed.Add(CreateBookEntry(book, user));
        }

        return XmlResult(feed);
    }

    private async Task<(bool Authenticated, User? User)> AuthenticateAsync()
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            var userId = User.GetUserId();
            var user = userId != Guid.Empty ? _userManager.GetUserById(userId) : null;
            return (true, user);
        }

        var authHeader = Request.Headers.Authorization.ToString();
        if (!string.IsNullOrEmpty(authHeader)
            && AuthenticationHeaderValue.TryParse(authHeader, out var parsed)
            && string.Equals(parsed.Scheme, "Basic", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(parsed.Parameter))
        {
            try
            {
                var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(parsed.Parameter));
                var sep = decoded.IndexOf(':', StringComparison.Ordinal);
                if (sep > 0)
                {
                    var username = decoded[..sep];
                    var password = decoded[(sep + 1)..];
                    var remoteIp = HttpContext.Connection.RemoteIpAddress?.ToString() ?? string.Empty;
                    var authenticatedUser = await _userManager.AuthenticateUser(username, password, remoteIp, false).ConfigureAwait(false);
                    if (authenticatedUser is not null)
                    {
                        return (true, authenticatedUser);
                    }
                }
            }
            catch (FormatException)
            {
                return (false, null);
            }
        }

        return (false, null);
    }

    private IActionResult ChallengeBasic()
    {
        Response.Headers.WWWAuthenticate = "Basic realm=\"Jellyfin OPDS\"";
        return Unauthorized();
    }

    private static List<Book> GetCollectionBooks(BoxSet boxSet, User? user)
    {
        var children = user is null
            ? boxSet.GetLinkedChildren()
            : boxSet.GetLinkedChildren(user);

        return children
            .OfType<Book>()
            .ToList();
    }

    private List<Book> GetAccessibleBooks(User? user)
    {
        return _libraryManager.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = [BaseItemKind.Book],
            Recursive = true
        }).OfType<Book>().ToList();
    }

    private XElement CreateFeed(string id, string title, string selfHref)
    {
        return new XElement(
            Atom + "feed",
            new XAttribute(XNamespace.Xmlns + "opds", OpdsNs),
            new XAttribute(XNamespace.Xmlns + "pse", PseNs),
            new XAttribute(XNamespace.Xmlns + "dcterms", DcTerms),
            new XElement(Atom + "id", id),
            new XElement(Atom + "title", title),
            new XElement(Atom + "updated", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)),
            new XElement(Atom + "link", new XAttribute("rel", "self"), new XAttribute("href", selfHref), new XAttribute("type", "application/atom+xml;profile=opds-catalog")),
            new XElement(Atom + "link", new XAttribute("rel", "start"), new XAttribute("href", "/opds"), new XAttribute("type", "application/atom+xml;profile=opds-catalog")));
    }

    private static XElement CreateNavEntry(string id, string title, string summary, string href)
    {
        return new XElement(
            Atom + "entry",
            new XElement(Atom + "id", id),
            new XElement(Atom + "title", title),
            new XElement(Atom + "updated", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)),
            new XElement(Atom + "content", new XAttribute("type", "text"), summary),
            new XElement(Atom + "link", new XAttribute("rel", "subsection"), new XAttribute("href", href), new XAttribute("type", "application/atom+xml;profile=opds-catalog")));
    }

    private static XElement CreateBookEntry(Book book, User? user)
    {
        var ext = BookExtendedMetadataStore.Load(book.GetInternalMetadataPath());
        var entry = new XElement(
            Atom + "entry",
            new XElement(Atom + "id", $"urn:jellyfin:item:{book.Id:N}"),
            new XElement(Atom + "title", book.Name ?? string.Empty),
            new XElement(Atom + "updated", book.DateLastSaved.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)));

        if (!string.IsNullOrWhiteSpace(book.Overview))
        {
            entry.Add(new XElement(Atom + "content", new XAttribute("type", "text"), book.Overview));
        }

        if (!string.IsNullOrWhiteSpace(ext.Isbn))
        {
            entry.Add(new XElement(DcTerms + "identifier", $"urn:isbn:{ext.Isbn}"));
        }

        if (book.HasImage(ImageType.Primary))
        {
            entry.Add(new XElement(
                Atom + "link",
                new XAttribute("rel", "http://opds-spec.org/image"),
                new XAttribute("href", $"/Items/{book.Id:N}/Images/Primary"),
                new XAttribute("type", "image/jpeg")));
            entry.Add(new XElement(
                Atom + "link",
                new XAttribute("rel", "http://opds-spec.org/image/thumbnail"),
                new XAttribute("href", $"/Items/{book.Id:N}/Images/Primary?maxWidth=300"),
                new XAttribute("type", "image/jpeg")));
        }

        // OPDS-PSE page streaming link (does not require EnableContentDownloading)
        var pageCount = ext.PageCount ?? (book.RunTimeTicks.HasValue && book.RunTimeTicks.Value >= 10000 ? (int)(book.RunTimeTicks.Value / 10000) : 0);
        if (pageCount > 0)
        {
            entry.Add(new XElement(
                Atom + "link",
                new XAttribute("rel", "http://vaemendis.net/opds-pse/stream"),
                new XAttribute("href", $"/Books/{book.Id:N}/Pages/{{pageNumber}}"),
                new XAttribute("type", "image/jpeg"),
                new XAttribute(PseNs + "count", pageCount.ToString(CultureInfo.InvariantCulture))));
        }

        // Direct download acquisition link ONLY when EnableContentDownloading permits it
        var canDownload = user is not null ? book.CanDownload(user) : book.CanDownload();
        if (canDownload && !string.IsNullOrEmpty(book.Path))
        {
            var mimeType = MimeTypes.GetMimeType(book.Path);
            var safeFileName = DownloadResponseHelper.SanitizeDownloadFileName(book.Path, book.Name, mimeType);
            var link = new XElement(
                Atom + "link",
                new XAttribute("rel", "http://opds-spec.org/acquisition"),
                new XAttribute("href", $"/Items/{book.Id:N}/Download"),
                new XAttribute("type", mimeType),
                new XAttribute("title", safeFileName));

            if (System.IO.File.Exists(book.Path))
            {
                var fileInfo = new FileInfo(book.Path);
                link.Add(new XAttribute("length", fileInfo.Length.ToString(CultureInfo.InvariantCulture)));
            }

            entry.Add(link);
        }

        return entry;
    }

    private IActionResult XmlResult(XElement feed)
    {
        var doc = new XDocument(new XDeclaration("1.0", "utf-8", null), feed);
        return Content(doc.ToString(SaveOptions.DisableFormatting), AtomContentType, Encoding.UTF8);
    }
}
