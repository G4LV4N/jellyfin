namespace MediaBrowser.Model.HomeLayout;

/// <summary>
/// Supported carousel and section kinds for the customizable home page layout.
/// </summary>
public enum HomeCarouselKind
{
    /// <summary>Top "My Media" library folder strip.</summary>
    MyMedia = 0,

    /// <summary>In-progress video resume row.</summary>
    ContinueWatching = 1,

    /// <summary>Next unwatched TV episodes row.</summary>
    NextUp = 2,

    /// <summary>Recently added media row (overall or scoped to a library).</summary>
    LatestAdded = 3,

    /// <summary>Movies sorted by premiere/release date, newest first.</summary>
    RecentlyReleasedMovies = 4,

    /// <summary>TV episodes or series sorted by premiere/air date, newest first.</summary>
    RecentlyReleasedTv = 5,

    /// <summary>Custom genre-filtered carousel with optional media filter and sort order.</summary>
    Genre = 6,

    /// <summary>User favorites carousel with optional media type filter.</summary>
    Favorites = 7,

    /// <summary>Collections (BoxSet) carousel with dynamic collage covers.</summary>
    Collections = 8,

    /// <summary>Playlists carousel with dynamic collage covers.</summary>
    Playlists = 9,

    /// <summary>In-progress or recently read books, comics, and manga.</summary>
    ContinueReading = 10,

    /// <summary>In-progress audiobooks and music with folded next-chapter support.</summary>
    ContinueListening = 11
}
