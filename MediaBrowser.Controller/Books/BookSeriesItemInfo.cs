using System;

namespace MediaBrowser.Controller.Books;

/// <summary>
/// Lightweight entry for an issue or volume inside a <see cref="BookSeriesSummary"/>.
/// </summary>
/// <param name="Id">The item ID.</param>
/// <param name="Name">The item display name.</param>
/// <param name="Volume">Optional volume number.</param>
/// <param name="NumberText">Raw issue/chapter label (e.g., <c>"12.5"</c>).</param>
/// <param name="DecimalNumber">Parsed decimal number for sorting.</param>
/// <param name="PageCount">Total page count if known.</param>
/// <param name="ReadingDirection">Reading direction.</param>
/// <param name="IsManga">Whether tagged as manga.</param>
/// <param name="Played">Whether marked read/completed.</param>
/// <param name="PlaybackPositionTicks">Saved reading position in ticks.</param>
public sealed record BookSeriesItemInfo(
    Guid Id,
    string Name,
    int? Volume,
    string? NumberText,
    decimal? DecimalNumber,
    int? PageCount,
    BookReadingDirection ReadingDirection,
    bool IsManga,
    bool Played,
    long PlaybackPositionTicks);
