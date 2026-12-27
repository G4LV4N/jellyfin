namespace MediaBrowser.Model.Configuration;

/// <summary>
/// Grid border style used for dynamically generated collection and playlist covers.
/// </summary>
public enum DynamicCoverGridStyle
{
    /// <summary>
    /// Tiles are separated by subtle dark borders (#141414, 4px gap).
    /// </summary>
    Bordered = 0,

    /// <summary>
    /// Tiles are drawn edge-to-edge with no border gap.
    /// </summary>
    Borderless = 1
}
