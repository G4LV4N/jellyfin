using System;
using System.Collections.Generic;

namespace MediaBrowser.Controller.Books;

/// <summary>
/// Response payload describing all pages in a comic archive or PDF book.
/// </summary>
public sealed class BookArchivePagesResult
{
    /// <summary>
    /// Gets or sets the item ID.
    /// </summary>
    public Guid ItemId { get; set; }

    /// <summary>
    /// Gets or sets the total number of readable pages.
    /// </summary>
    public int PageCount { get; set; }

    /// <summary>
    /// Gets or sets the reading direction (<see cref="BookReadingDirection.Standard"/> or <see cref="BookReadingDirection.RightToLeft"/>).
    /// </summary>
    public BookReadingDirection ReadingDirection { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this item is manga.
    /// </summary>
    public bool IsManga { get; set; }

    /// <summary>
    /// Gets or sets the ordered list of page metadata entries.
    /// </summary>
    public IReadOnlyList<BookArchivePageInfo> Pages { get; set; } = [];
}
