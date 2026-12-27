namespace MediaBrowser.Controller.Books;

/// <summary>
/// Sidecar JSON metadata stored in an item's internal metadata folder for extended comic, manga, and book fields
/// without requiring custom SQLite schema migrations.
/// </summary>
public sealed class BookExtendedMetadata
{
    /// <summary>
    /// Gets or sets the reading direction (<see cref="BookReadingDirection.Standard"/> or <see cref="BookReadingDirection.RightToLeft"/>).
    /// </summary>
    public BookReadingDirection ReadingDirection { get; set; } = BookReadingDirection.Standard;

    /// <summary>
    /// Gets or sets a value indicating whether this item is tagged as manga.
    /// </summary>
    public bool IsManga { get; set; }

    /// <summary>
    /// Gets or sets the raw issue/chapter number text (for example <c>"12.5"</c> or <c>"0"</c>).
    /// </summary>
    public string? NumberText { get; set; }

    /// <summary>
    /// Gets or sets the parsed decimal issue/chapter number for accurate sorting of decimal chapters and specials.
    /// </summary>
    public decimal? DecimalNumber { get; set; }

    /// <summary>
    /// Gets or sets the total issue count in the series or volume.
    /// </summary>
    public int? Count { get; set; }

    /// <summary>
    /// Gets or sets the volume number.
    /// </summary>
    public int? Volume { get; set; }

    /// <summary>
    /// Gets or sets the publisher imprint.
    /// </summary>
    public string? Imprint { get; set; }

    /// <summary>
    /// Gets or sets the story arc name.
    /// </summary>
    public string? StoryArc { get; set; }

    /// <summary>
    /// Gets or sets the story arc position/number.
    /// </summary>
    public string? StoryArcNumber { get; set; }

    /// <summary>
    /// Gets or sets the age rating (for example <c>"Teen"</c>, <c>"Mature 17+"</c>).
    /// </summary>
    public string? AgeRating { get; set; }

    /// <summary>
    /// Gets or sets the external web URL from ComicInfo or series metadata.
    /// </summary>
    public string? Web { get; set; }

    /// <summary>
    /// Gets or sets the alternate or original-language series title.
    /// </summary>
    public string? AlternateSeries { get; set; }

    /// <summary>
    /// Gets or sets the series publication status (for example <c>"Continuing"</c>, <c>"Ended"</c>).
    /// </summary>
    public string? SeriesStatus { get; set; }

    /// <summary>
    /// Gets or sets the ISBN identifier if present.
    /// </summary>
    public string? Isbn { get; set; }

    /// <summary>
    /// Gets or sets the accurate page count (excluding metadata/hidden files).
    /// </summary>
    public int? PageCount { get; set; }
}
