using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Controller.Books;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Api.Helpers;

/// <summary>
/// Shared helper for grouping books/comics into naturally sorted series summaries with completion counts.
/// </summary>
public static class BookSeriesHelper
{
    /// <summary>
    /// Groups accessible books into naturally sorted <see cref="BookSeriesSummary"/> entries with progress stats.
    /// </summary>
    /// <param name="books">Books accessible to the requesting user.</param>
    /// <param name="user">The requesting user.</param>
    /// <param name="userDataManager">User data manager for reading progress.</param>
    /// <returns>Sorted list of series summaries.</returns>
    public static IReadOnlyList<BookSeriesSummary> BuildSeriesSummaries(
        IReadOnlyList<Book> books,
        User? user,
        IUserDataManager userDataManager)
    {
        var grouped = books
            .GroupBy(b => string.IsNullOrWhiteSpace(b.SeriesName) ? b.Name : b.SeriesName.Trim(), StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, NaturalSortComparer.Instance);

        var results = new List<BookSeriesSummary>();

        foreach (var group in grouped)
        {
            var itemInfos = group
                .Select(b =>
                {
                    var ext = BookExtendedMetadataStore.Load(b.GetInternalMetadataPath());
                    var userData = user is not null ? userDataManager.GetUserData(user, b) : null;
                    var volume = ext.Volume ?? b.ParentIndexNumber;
                    var decNum = ext.DecimalNumber ?? (b.IndexNumber.HasValue ? (decimal?)b.IndexNumber.Value : null);
                    var numText = ext.NumberText ?? b.IndexNumber?.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    var pageCount = ext.PageCount ?? (b.RunTimeTicks.HasValue && b.RunTimeTicks.Value >= 10000 ? (int)(b.RunTimeTicks.Value / 10000) : null);

                    return new BookSeriesItemInfo(
                        Id: b.Id,
                        Name: b.Name ?? string.Empty,
                        Volume: volume,
                        NumberText: numText,
                        DecimalNumber: decNum,
                        PageCount: pageCount,
                        ReadingDirection: ext.ReadingDirection,
                        IsManga: ext.IsManga,
                        Played: userData?.Played ?? false,
                        PlaybackPositionTicks: userData?.PlaybackPositionTicks ?? 0);
                })
                .OrderBy(i => i.Volume ?? int.MaxValue)
                .ThenBy(i => i.DecimalNumber ?? decimal.MaxValue)
                .ThenBy(i => i.Name, NaturalSortComparer.Instance)
                .ToList();

            var total = itemInfos.Count;
            var read = itemInfos.Count(i => i.Played);
            var inProgress = itemInfos.Count(i => !i.Played && i.PlaybackPositionTicks > 0);
            var unread = total - read - inProgress;
            var percent = total > 0 ? Math.Round(read * 100.0 / total, 1) : 0;

            results.Add(new BookSeriesSummary
            {
                SeriesName = group.Key,
                TotalCount = total,
                ReadCount = read,
                InProgressCount = inProgress,
                UnreadCount = unread,
                PercentComplete = percent,
                Items = itemInfos
            });
        }

        return results;
    }
}
