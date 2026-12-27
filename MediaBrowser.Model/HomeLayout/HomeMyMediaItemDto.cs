using System;

namespace MediaBrowser.Model.HomeLayout;

/// <summary>
/// Represents a single folder/view entry in the user's "My Media" bar.
/// </summary>
public sealed class HomeMyMediaItemDto
{
    /// <summary>Gets or sets the library view item id.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the display name of the library view.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional collection type (e.g. movies, tvshows, books, boxsets, playlists).</summary>
    public string? CollectionType { get; set; }

    /// <summary>Gets or sets a value indicating whether the view is visible in the top My Media bar.</summary>
    public bool Visible { get; set; } = true;

    /// <summary>Gets or sets the zero-based sort order within the My Media bar.</summary>
    public int Order { get; set; }
}
