using System;

namespace MediaBrowser.Model.HomeLayout;

/// <summary>
/// Configuration for a single home page section or carousel row.
/// </summary>
public sealed class HomeSectionConfigDto
{
    /// <summary>Gets or sets the stable unique identifier for this carousel instance.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the carousel kind.</summary>
    public HomeCarouselKind Kind { get; set; }

    /// <summary>Gets or sets the user-facing title displayed above the carousel.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether this section is shown on the home page.</summary>
    public bool Visible { get; set; } = true;

    /// <summary>Gets or sets the zero-based sort order on the home page.</summary>
    public int Order { get; set; }

    /// <summary>Gets or sets the maximum number of items returned for this carousel (1 to 60).</summary>
    public int Limit { get; set; } = 16;

    /// <summary>Gets or sets an optional library/parent view id to scope the carousel.</summary>
    public Guid? LibraryId { get; set; }

    /// <summary>Gets or sets the genre name for <see cref="HomeCarouselKind.Genre"/> rows.</summary>
    public string? Genre { get; set; }

    /// <summary>
    /// Gets or sets an optional media filter (<c>all</c>, <c>movies</c>, <c>shows</c>, <c>episodes</c>,
    /// <c>books</c>, <c>music</c>).
    /// </summary>
    public string? MediaFilter { get; set; }

    /// <summary>
    /// Gets or sets an optional sort mode (<c>premiereDate</c>, <c>dateCreated</c>, <c>rating</c>, <c>name</c>).
    /// </summary>
    public string? SortBy { get; set; }

    /// <summary>
    /// Gets or sets the mode for <see cref="HomeCarouselKind.RecentlyReleasedTv"/> (<c>episodes</c> or <c>shows</c>).
    /// </summary>
    public string? TvMode { get; set; }
}
