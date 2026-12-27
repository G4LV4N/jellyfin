using System.Collections.Generic;

namespace MediaBrowser.Model.HomeLayout;

/// <summary>
/// Persisted per-user Emby-style home page layout configuration.
/// </summary>
public sealed class HomeLayoutDto
{
    /// <summary>Gets or sets the schema version for forward-compatible migrations.</summary>
    public int Version { get; set; } = 1;

    /// <summary>Gets or sets a value indicating whether the user has saved a custom layout.</summary>
    public bool HasCustomLayout { get; set; }

    /// <summary>Gets or sets the ordered list of My Media folders with visibility toggles.</summary>
    public List<HomeMyMediaItemDto> MyMedia { get; set; } = [];

    /// <summary>Gets or sets the ordered list of home page carousels and sections.</summary>
    public List<HomeSectionConfigDto> Sections { get; set; } = [];
}
