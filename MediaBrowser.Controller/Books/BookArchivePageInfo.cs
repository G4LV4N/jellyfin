namespace MediaBrowser.Controller.Books;

/// <summary>
/// Metadata describing a single readable page inside a comic archive or PDF.
/// </summary>
public sealed class BookArchivePageInfo
{
    /// <summary>
    /// Gets or sets the zero-based page index.
    /// </summary>
    public int Index { get; set; }

    /// <summary>
    /// Gets or sets the page filename or label.
    /// </summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the pixel width of the page (0 if not yet measured).
    /// </summary>
    public int Width { get; set; }

    /// <summary>
    /// Gets or sets the pixel height of the page (0 if not yet measured).
    /// </summary>
    public int Height { get; set; }

    /// <summary>
    /// Gets or sets the MIME content type of the page image.
    /// </summary>
    public string ContentType { get; set; } = "application/octet-stream";

    /// <summary>
    /// Gets or sets the uncompressed page byte size if known.
    /// </summary>
    public long SizeBytes { get; set; }
}
