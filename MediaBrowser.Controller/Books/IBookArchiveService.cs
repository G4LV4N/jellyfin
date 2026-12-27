using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Model.Drawing;

namespace MediaBrowser.Controller.Books;

/// <summary>
/// Shared archive reading, natural page sorting, safe metadata extraction, cover extraction,
/// and cached page-image streaming service for comics (CBZ/CBR/CB7/CBT) and PDF books.
/// </summary>
public interface IBookArchiveService
{
    /// <summary>
    /// Returns the naturally sorted page list, dimensions, and reading direction for a comic archive or PDF.
    /// </summary>
    /// <param name="item">The book/comic item.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The pages result, or <c>null</c> if unsupported or missing.</returns>
    Task<BookArchivePagesResult?> GetPagesAsync(Book item, CancellationToken cancellationToken);

    /// <summary>
    /// Returns a cached (and optionally width-resized) single page image stream for the requested page index.
    /// </summary>
    /// <param name="item">The book/comic item.</param>
    /// <param name="pageIndex">Zero-based page index.</param>
    /// <param name="maxWidth">Optional maximum output width in pixels.</param>
    /// <param name="format">Optional output image format (e.g., <c>webp</c>, <c>jpg</c>, <c>png</c>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The image file path and MIME content type, or <c>null</c> if out of range or unavailable.</returns>
    Task<(string FilePath, string ContentType)?> GetPageImageAsync(
        Book item,
        int pageIndex,
        int? maxWidth,
        string? format,
        CancellationToken cancellationToken);

    /// <summary>
    /// Safely reads a named internal metadata entry (such as <c>ComicInfo.xml</c>) from a CBZ/CBR/CB7/CBT archive.
    /// Enforces zip-slip protection and <see cref="BookArchiveSafety.MaxMetadataBytes"/>.
    /// </summary>
    /// <param name="filePath">Path to the comic archive file.</param>
    /// <param name="entryFileName">Target filename (case-insensitive match).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A positioned memory stream containing the entry contents, or <c>null</c> if not found.</returns>
    Task<MemoryStream?> ReadInternalEntryAsync(string filePath, string entryFileName, CancellationToken cancellationToken);

    /// <summary>
    /// Extracts the true cover image from a comic archive (preferring <c>cover.*</c>, else first naturally sorted image)
    /// or page 1 from a PDF file.
    /// </summary>
    /// <param name="item">The book/comic item.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The cover image stream and detected format, or <c>null</c> if unavailable.</returns>
    Task<(Stream Stream, ImageFormat Format)?> ExtractCoverAsync(Book item, CancellationToken cancellationToken);

    /// <summary>
    /// Returns an accurate readable page count (ignoring metadata/hidden OS entries) for a comic archive or PDF.
    /// </summary>
    /// <param name="filePath">Path to the book/comic file.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The accurate page count, or <c>null</c> if unsupported.</returns>
    Task<int?> GetAccuratePageCountAsync(string filePath, CancellationToken cancellationToken);
}
