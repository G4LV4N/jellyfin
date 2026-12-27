namespace MediaBrowser.Model.Configuration;

/// <summary>
/// Configuration options controlling automatic Emby-style dynamic cover generation for Collections and Playlists.
/// </summary>
public class DynamicCoverOptions
{
    /// <summary>
    /// Gets or sets a value indicating whether automatic dynamic cover generation is enabled.
    /// </summary>
    public bool EnableAutoCovers { get; set; } = true;

    /// <summary>
    /// Gets or sets the grid border style for generated collage covers.
    /// </summary>
    public DynamicCoverGridStyle GridStyle { get; set; } = DynamicCoverGridStyle.Bordered;

    /// <summary>
    /// Gets or sets the framing mode (Auto, Portrait, or Square).
    /// </summary>
    public DynamicCoverFramingMode FramingMode { get; set; } = DynamicCoverFramingMode.Auto;

    /// <summary>
    /// Gets or sets a value indicating whether to draw fallback overlay text when no usable artwork exists.
    /// </summary>
    public bool EnableFallbackOverlayText { get; set; } = true;

    /// <summary>
    /// Gets or sets the maximum number of tiles rendered in a collage (clamped between 1 and 4).
    /// </summary>
    public int MaxTileCount { get; set; } = 4;

    /// <summary>
    /// Gets or sets the debounce window in seconds before regenerating covers after membership changes.
    /// </summary>
    public int DebounceSeconds { get; set; } = 3;
}
