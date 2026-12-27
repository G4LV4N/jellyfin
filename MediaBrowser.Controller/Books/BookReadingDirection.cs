namespace MediaBrowser.Controller.Books;

/// <summary>
/// Reading direction for books, comics, and manga.
/// </summary>
public enum BookReadingDirection
{
    /// <summary>
    /// Standard left-to-right reading order.
    /// </summary>
    Standard = 0,

    /// <summary>
    /// Right-to-left reading order (manga).
    /// </summary>
    RightToLeft = 1
}
