namespace MediaBrowser.Model.Configuration;

/// <summary>
/// Aspect-ratio framing mode used for dynamically generated collection and playlist covers.
/// </summary>
public enum DynamicCoverFramingMode
{
    /// <summary>
    /// Automatically chooses portrait (400x600) for movies, shows, books, comics, and BoxSets,
    /// and square (600x600) for audio-only or mixed playlists.
    /// </summary>
    Auto = 0,

    /// <summary>
    /// Always generates portrait poster covers (400x600).
    /// </summary>
    Portrait = 1,

    /// <summary>
    /// Always generates square album-style covers (600x600).
    /// </summary>
    Square = 2
}
