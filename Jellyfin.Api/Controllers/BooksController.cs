using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Api.Extensions;
using Jellyfin.Api.Helpers;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Books;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Api.Controllers;

/// <summary>
/// Authenticated endpoints for Komga-grade page-by-page comic/PDF reading, extended metadata,
/// and naturally sorted book/comic series summaries. Reading pages does NOT require <c>EnableContentDownloading</c>.
/// </summary>
[Route("Books")]
[Authorize]
public sealed class BooksController : BaseJellyfinApiController
{
    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;
    private readonly IUserDataManager _userDataManager;
    private readonly IBookArchiveService _bookArchiveService;

    /// <summary>
    /// Initializes a new instance of the <see cref="BooksController"/> class.
    /// </summary>
    /// <param name="libraryManager">Library manager.</param>
    /// <param name="userManager">User manager.</param>
    /// <param name="userDataManager">User data manager.</param>
    /// <param name="bookArchiveService">Shared book/comic archive service.</param>
    public BooksController(
        ILibraryManager libraryManager,
        IUserManager userManager,
        IUserDataManager userDataManager,
        IBookArchiveService bookArchiveService)
    {
        _libraryManager = libraryManager;
        _userManager = userManager;
        _userDataManager = userDataManager;
        _bookArchiveService = bookArchiveService;
    }

    /// <summary>
    /// Gets the page list, page count, dimensions, and reading direction for a comic archive or PDF.
    /// </summary>
    /// <param name="itemId">Book or comic item ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">Page metadata returned.</response>
    /// <response code="404">Item not found or unsupported format.</response>
    /// <returns>A <see cref="BookArchivePagesResult"/>.</returns>
    [HttpGet("{itemId}/Pages")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<BookArchivePagesResult>> GetPages(
        [FromRoute, Required] Guid itemId,
        CancellationToken cancellationToken)
    {
        var user = _userManager.GetUserById(User.GetUserId());
        var item = _libraryManager.GetItemById<Book>(itemId, user);
        if (item is null)
        {
            return NotFound();
        }

        var result = await _bookArchiveService.GetPagesAsync(item, cancellationToken).ConfigureAwait(false);
        return result is null ? NotFound() : Ok(result);
    }

    /// <summary>
    /// Streams a cached single page image by zero-based index with optional width resize and format conversion.
    /// </summary>
    /// <param name="itemId">Book or comic item ID.</param>
    /// <param name="pageIndex">Zero-based page index.</param>
    /// <param name="maxWidth">Optional maximum image width in pixels.</param>
    /// <param name="format">Optional output format (<c>webp</c>, <c>jpg</c>, <c>png</c>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">Page image returned.</response>
    /// <response code="404">Item or page not found.</response>
    /// <returns>The page image file stream.</returns>
    [HttpGet("{itemId}/Pages/{pageIndex}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetPageImage(
        [FromRoute, Required] Guid itemId,
        [FromRoute, Required] int pageIndex,
        [FromQuery] int? maxWidth,
        [FromQuery] string? format,
        CancellationToken cancellationToken)
    {
        if (pageIndex < 0)
        {
            return NotFound();
        }

        var user = _userManager.GetUserById(User.GetUserId());
        var item = _libraryManager.GetItemById<Book>(itemId, user);
        if (item is null)
        {
            return NotFound();
        }

        var page = await _bookArchiveService.GetPageImageAsync(item, pageIndex, maxWidth, format, cancellationToken).ConfigureAwait(false);
        if (page is null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "private, max-age=86400";
        return PhysicalFile(page.Value.FilePath, page.Value.ContentType, enableRangeProcessing: true);
    }

    /// <summary>
    /// Gets extended comic/manga/book metadata (reading direction, decimal chapter number, story arc, imprint, etc.).
    /// </summary>
    /// <param name="itemId">Book or comic item ID.</param>
    /// <response code="200">Extended metadata returned.</response>
    /// <response code="404">Item not found.</response>
    /// <returns>The <see cref="BookExtendedMetadata"/>.</returns>
    [HttpGet("{itemId}/ExtendedMetadata")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<BookExtendedMetadata> GetExtendedMetadata([FromRoute, Required] Guid itemId)
    {
        var user = _userManager.GetUserById(User.GetUserId());
        var item = _libraryManager.GetItemById<Book>(itemId, user);
        if (item is null)
        {
            return NotFound();
        }

        return Ok(BookExtendedMetadataStore.Load(item.GetInternalMetadataPath()));
    }

    /// <summary>
    /// Lists all accessible books/comics grouped by series with natural sorting and completion progress.
    /// </summary>
    /// <response code="200">Series summaries returned.</response>
    /// <returns>Naturally sorted list of <see cref="BookSeriesSummary"/>.</returns>
    [HttpGet("Series")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<BookSeriesSummary>> GetSeries()
    {
        var user = _userManager.GetUserById(User.GetUserId());
        var books = _libraryManager.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = [BaseItemKind.Book],
            Recursive = true
        }).OfType<Book>().ToList();

        return Ok(BookSeriesHelper.BuildSeriesSummaries(books, user, _userDataManager));
    }

    /// <summary>
    /// Gets a single series summary with naturally sorted issues/volumes and completion counts.
    /// </summary>
    /// <param name="seriesName">Series name.</param>
    /// <response code="200">Series summary returned.</response>
    /// <response code="404">Series not found.</response>
    /// <returns>The <see cref="BookSeriesSummary"/>.</returns>
    [HttpGet("Series/{seriesName}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<BookSeriesSummary> GetSeriesByName([FromRoute, Required] string seriesName)
    {
        var user = _userManager.GetUserById(User.GetUserId());
        var books = _libraryManager.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = [BaseItemKind.Book],
            Recursive = true
        }).OfType<Book>().ToList();

        var match = BookSeriesHelper.BuildSeriesSummaries(books, user, _userDataManager)
            .FirstOrDefault(s => string.Equals(s.SeriesName, seriesName, StringComparison.OrdinalIgnoreCase));

        return match is null ? NotFound() : Ok(match);
    }
}
