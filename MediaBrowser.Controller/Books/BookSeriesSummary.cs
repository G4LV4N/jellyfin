using System;
using System.Collections.Generic;

namespace MediaBrowser.Controller.Books;

/// <summary>
/// Series-level summary with completion progress and naturally sorted issues/volumes.
/// </summary>
public sealed class BookSeriesSummary
{
    /// <summary>
    /// Gets or sets the series name.
    /// </summary>
    public string SeriesName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the total number of issues/volumes in the series.
    /// </summary>
    public int TotalCount { get; set; }

    /// <summary>
    /// Gets or sets the number of completed/read items.
    /// </summary>
    public int ReadCount { get; set; }

    /// <summary>
    /// Gets or sets the number of in-progress items.
    /// </summary>
    public int InProgressCount { get; set; }

    /// <summary>
    /// Gets or sets the number of unread items.
    /// </summary>
    public int UnreadCount { get; set; }

    /// <summary>
    /// Gets or sets the completion percentage (0..100).
    /// </summary>
    public double PercentComplete { get; set; }

    /// <summary>
    /// Gets or sets the naturally sorted items belonging to this series.
    /// </summary>
    public IReadOnlyList<BookSeriesItemInfo> Items { get; set; } = [];
}
