using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Threading.Tasks;
using Jellyfin.Api.Extensions;
using Jellyfin.Api.Helpers;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Common.Extensions;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Collections;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Playlists;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.HomeLayout;
using MediaBrowser.Model.Library;
using MediaBrowser.Model.Querying;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Api.Controllers;

/// <summary>
/// Endpoints for per-user Emby-style home page layout customization and carousel queries.
/// All endpoints enforce user permissions and parental rating filters via <see cref="InternalItemsQuery"/>.
/// </summary>
[Route("HomeLayout")]
[Authorize]
public sealed class HomeLayoutController : BaseJellyfinApiController
{
    private readonly IDisplayPreferencesManager _displayPreferencesManager;
    private readonly IUserViewManager _userViewManager;
    private readonly IUserManager _userManager;
    private readonly ILibraryManager _libraryManager;
    private readonly IUserDataManager _userDataManager;
    private readonly IDtoService _dtoService;
    private readonly ICollectionManager _collectionManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="HomeLayoutController"/> class.
    /// </summary>
    /// <param name="displayPreferencesManager">Display preferences manager.</param>
    /// <param name="userViewManager">User view manager.</param>
    /// <param name="userManager">User manager.</param>
    /// <param name="libraryManager">Library manager.</param>
    /// <param name="userDataManager">User data manager.</param>
    /// <param name="dtoService">DTO service.</param>
    /// <param name="collectionManager">Collection manager.</param>
    public HomeLayoutController(
        IDisplayPreferencesManager displayPreferencesManager,
        IUserViewManager userViewManager,
        IUserManager userManager,
        ILibraryManager libraryManager,
        IUserDataManager userDataManager,
        IDtoService dtoService,
        ICollectionManager collectionManager)
    {
        _displayPreferencesManager = displayPreferencesManager;
        _userViewManager = userViewManager;
        _userManager = userManager;
        _libraryManager = libraryManager;
        _userDataManager = userDataManager;
        _dtoService = dtoService;
        _collectionManager = collectionManager;
    }

    /// <summary>
    /// Gets the authenticated user's home page layout (My Media bar order/visibility and carousels).
    /// </summary>
    /// <response code="200">Home layout returned.</response>
    /// <returns>The <see cref="HomeLayoutDto"/>.</returns>
    [HttpGet("")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<HomeLayoutDto> GetHomeLayout()
    {
        var user = GetCurrentUser();
        return Ok(HomeLayoutStore.Load(user, _displayPreferencesManager, _userViewManager));
    }

    /// <summary>
    /// Saves the authenticated user's custom home page layout and syncs My Media order/exclusions.
    /// </summary>
    /// <param name="layout">The layout configuration to save.</param>
    /// <response code="200">Saved home layout returned.</response>
    /// <returns>The normalized <see cref="HomeLayoutDto"/>.</returns>
    [HttpPut("")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<HomeLayoutDto>> UpdateHomeLayout([FromBody, Required] HomeLayoutDto layout)
    {
        var user = GetCurrentUser();
        var saved = await HomeLayoutStore.SaveAsync(
            user,
            layout,
            _displayPreferencesManager,
            _userViewManager,
            _userManager).ConfigureAwait(false);

        return Ok(saved);
    }

    /// <summary>
    /// Resets the authenticated user's home page layout back to defaults.
    /// </summary>
    /// <response code="200">Default home layout returned.</response>
    /// <returns>The default <see cref="HomeLayoutDto"/>.</returns>
    [HttpPost("Reset")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<HomeLayoutDto>> ResetHomeLayout()
    {
        var user = GetCurrentUser();
        var reset = await HomeLayoutStore.ResetAsync(
            user,
            _displayPreferencesManager,
            _userViewManager,
            _userManager).ConfigureAwait(false);

        return Ok(reset);
    }

    /// <summary>
    /// Lists distinct genre names accessible to the authenticated user for the Genre carousel picker.
    /// </summary>
    /// <response code="200">Genre names returned.</response>
    /// <returns>Sorted list of genre names.</returns>
    [HttpGet("Genres")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<List<string>> GetAvailableGenres()
    {
        var user = GetCurrentUser();
        var genres = _libraryManager.GetGenres(new InternalItemsQuery(user)
        {
            Recursive = true,
            IncludeItemTypes =
            [
                BaseItemKind.Movie,
                BaseItemKind.Series,
                BaseItemKind.Book,
                BaseItemKind.AudioBook,
                BaseItemKind.MusicAlbum,
                BaseItemKind.Audio
            ]
        });

        var names = genres.Items
            .Select(g => g.Item.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return Ok(names);
    }

    /// <summary>
    /// Executes the item query for a single configured home page carousel.
    /// </summary>
    /// <param name="sectionId">The configured section identifier.</param>
    /// <param name="limit">Optional override for the maximum number of items to return.</param>
    /// <response code="200">Carousel items returned.</response>
    /// <response code="404">Configured section not found.</response>
    /// <returns>A <see cref="QueryResult{BaseItemDto}"/>.</returns>
    [HttpGet("Sections/{sectionId}/Items")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<QueryResult<BaseItemDto>>> GetSectionItems(
        [FromRoute, Required] string sectionId,
        [FromQuery] int? limit)
    {
        var user = GetCurrentUser();
        var layout = HomeLayoutStore.Load(user, _displayPreferencesManager, _userViewManager);
        var section = layout.Sections.FirstOrDefault(s => string.Equals(s.Id, sectionId, StringComparison.OrdinalIgnoreCase));
        if (section is null)
        {
            return NotFound();
        }

        var take = Math.Clamp(limit ?? section.Limit, 1, 60);
        var items = await QuerySectionItemsAsync(user, section, take).ConfigureAwait(false);
        var dtoOptions = new DtoOptions
        {
            Fields =
            [
                ItemFields.PrimaryImageAspectRatio,
                ItemFields.CanDownload,
                ItemFields.Overview,
                ItemFields.DateCreated,
                ItemFields.Genres,
                ItemFields.ChildCount
            ]
        };

        var dtos = _dtoService.GetBaseItemDtos(items, dtoOptions, user);
        return Ok(new QueryResult<BaseItemDto>(0, dtos.Count, dtos));
    }

    /// <summary>
    /// Queries items directly for any supported home screen section kind without requiring a saved layout entry.
    /// Enforces user permissions and parental rating filters via <see cref="InternalItemsQuery"/>.
    /// </summary>
    /// <param name="kind">The home carousel kind to query.</param>
    /// <param name="limit">Maximum number of items to return (1 to 60).</param>
    /// <param name="genre">Optional genre filter (required for <see cref="HomeCarouselKind.Genre"/>).</param>
    /// <param name="mediaFilter">Optional media filter (<c>all</c>, <c>movies</c>, <c>shows</c>, <c>episodes</c>, <c>books</c>, <c>music</c>).</param>
    /// <param name="sortBy">Optional sort mode (<c>premiereDate</c>, <c>dateCreated</c>, <c>rating</c>, <c>name</c>).</param>
    /// <param name="tvMode">Optional TV mode (<c>episodes</c> or <c>shows</c>).</param>
    /// <param name="libraryId">Optional parent library view id.</param>
    /// <response code="200">Carousel items returned.</response>
    /// <returns>A <see cref="QueryResult{BaseItemDto}"/>.</returns>
    [HttpGet("Query")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<QueryResult<BaseItemDto>>> QuerySectionItems(
        [FromQuery, Required] HomeCarouselKind kind,
        [FromQuery] int limit = 16,
        [FromQuery] string? genre = null,
        [FromQuery] string? mediaFilter = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? tvMode = null,
        [FromQuery] Guid? libraryId = null)
    {
        var user = GetCurrentUser();
        var take = Math.Clamp(limit, 1, 60);
        var section = new HomeSectionConfigDto
        {
            Id = "direct-query",
            Kind = kind,
            Limit = take,
            Genre = string.IsNullOrWhiteSpace(genre) ? null : genre.Trim(),
            MediaFilter = string.IsNullOrWhiteSpace(mediaFilter) ? null : mediaFilter.Trim().ToLowerInvariant(),
            SortBy = string.IsNullOrWhiteSpace(sortBy) ? null : sortBy.Trim(),
            TvMode = string.Equals(tvMode, "shows", StringComparison.OrdinalIgnoreCase) ? "shows" : "episodes",
            LibraryId = libraryId
        };

        var items = await QuerySectionItemsAsync(user, section, take).ConfigureAwait(false);
        var dtoOptions = new DtoOptions
        {
            Fields =
            [
                ItemFields.PrimaryImageAspectRatio,
                ItemFields.CanDownload,
                ItemFields.Overview,
                ItemFields.DateCreated,
                ItemFields.Genres,
                ItemFields.ChildCount
            ]
        };

        var dtos = _dtoService.GetBaseItemDtos(items, dtoOptions, user);
        return Ok(new QueryResult<BaseItemDto>(0, dtos.Count, dtos));
    }

    private User GetCurrentUser()
    {
        var userId = User.GetUserId();
        return _userManager.GetUserById(userId) ?? throw new ResourceNotFoundException();
    }

    private async Task<List<BaseItem>> QuerySectionItemsAsync(User user, HomeSectionConfigDto section, int limit)
    {
        return section.Kind switch
        {
            HomeCarouselKind.RecentlyReleasedMovies => QueryRecentlyReleasedMovies(user, section, limit),
            HomeCarouselKind.RecentlyReleasedTv => QueryRecentlyReleasedTv(user, section, limit),
            HomeCarouselKind.Genre => QueryGenreCarousel(user, section, limit),
            HomeCarouselKind.Favorites => QueryFavoritesCarousel(user, section, limit),
            HomeCarouselKind.Collections => await QueryCollectionsCarouselAsync(user, limit).ConfigureAwait(false),
            HomeCarouselKind.Playlists => QueryPlaylistsCarousel(user, limit),
            HomeCarouselKind.ContinueReading => QueryContinueReadingCarousel(user, section, limit),
            HomeCarouselKind.ContinueListening => QueryContinueListeningCarousel(user, section, limit),
            HomeCarouselKind.LatestAdded => QueryLatestAdded(user, section, limit),
            HomeCarouselKind.ContinueWatching => QueryContinueWatching(user, section, limit),
            HomeCarouselKind.NextUp => QueryContinueWatching(user, section, limit),
            HomeCarouselKind.MyMedia => _userViewManager.GetUserViews(new UserViewQuery { User = user, IncludeHidden = false }).Cast<BaseItem>().ToList(),
            _ => []
        };
    }

    private List<BaseItem> QueryRecentlyReleasedMovies(User user, HomeSectionConfigDto section, int limit)
    {
        var query = new InternalItemsQuery(user)
        {
            IncludeItemTypes = [BaseItemKind.Movie],
            Recursive = true,
            ParentId = section.LibraryId ?? Guid.Empty,
            DtoOptions = new DtoOptions(true)
        };

        return _libraryManager.GetItemList(query)
            .OrderByDescending(i => i.PremiereDate.HasValue || i.ProductionYear is > 0 and < 9999)
            .ThenByDescending(GetEffectiveReleaseDate)
            .ThenByDescending(i => i.DateCreated)
            .Take(limit)
            .ToList();
    }

    private List<BaseItem> QueryRecentlyReleasedTv(User user, HomeSectionConfigDto section, int limit)
    {
        var itemType = string.Equals(section.TvMode, "shows", StringComparison.OrdinalIgnoreCase)
            ? BaseItemKind.Series
            : BaseItemKind.Episode;

        var query = new InternalItemsQuery(user)
        {
            IncludeItemTypes = [itemType],
            Recursive = true,
            ParentId = section.LibraryId ?? Guid.Empty,
            DtoOptions = new DtoOptions(true)
        };

        return _libraryManager.GetItemList(query)
            .OrderByDescending(i => i.PremiereDate.HasValue || i.ProductionYear is > 0 and < 9999)
            .ThenByDescending(GetEffectiveReleaseDate)
            .ThenByDescending(i => i.DateCreated)
            .Take(limit)
            .ToList();
    }

    private List<BaseItem> QueryGenreCarousel(User user, HomeSectionConfigDto section, int limit)
    {
        if (string.IsNullOrWhiteSpace(section.Genre))
        {
            return [];
        }

        var query = new InternalItemsQuery(user)
        {
            Recursive = true,
            IncludeItemTypes = ResolveItemTypes(section.MediaFilter),
            Genres = [section.Genre],
            ParentId = section.LibraryId ?? Guid.Empty,
            DtoOptions = new DtoOptions(true)
        };

        var items = _libraryManager.GetItemList(query);
        IEnumerable<BaseItem> ordered = (section.SortBy?.ToLowerInvariant()) switch
        {
            "premieredate" => items
                .OrderByDescending(i => i.PremiereDate.HasValue || i.ProductionYear is > 0 and < 9999)
                .ThenByDescending(GetEffectiveReleaseDate)
                .ThenByDescending(i => i.DateCreated),
            "rating" => items
                .OrderByDescending(i => i.CommunityRating ?? 0f)
                .ThenBy(i => i.SortName ?? i.Name, StringComparer.OrdinalIgnoreCase),
            "name" => items.OrderBy(i => i.SortName ?? i.Name, StringComparer.OrdinalIgnoreCase),
            _ => items.OrderByDescending(i => i.DateCreated)
        };

        return ordered.Take(limit).ToList();
    }

    private static DateTime GetEffectiveReleaseDate(BaseItem item)
    {
        if (item.PremiereDate.HasValue)
        {
            return item.PremiereDate.Value;
        }

        if (item.ProductionYear is > 0 and < 9999)
        {
            return new DateTime(item.ProductionYear.Value, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        }

        return DateTime.MinValue;
    }

    private List<BaseItem> QueryFavoritesCarousel(User user, HomeSectionConfigDto section, int limit)
    {
        var query = new InternalItemsQuery(user)
        {
            Recursive = true,
            IsFavorite = true,
            IncludeItemTypes = string.IsNullOrWhiteSpace(section.MediaFilter) || string.Equals(section.MediaFilter, "all", StringComparison.OrdinalIgnoreCase)
                ? [BaseItemKind.Movie, BaseItemKind.Series, BaseItemKind.Episode, BaseItemKind.Book, BaseItemKind.AudioBook, BaseItemKind.MusicAlbum, BaseItemKind.Audio]
                : ResolveItemTypes(section.MediaFilter),
            ParentId = section.LibraryId ?? Guid.Empty
        };

        return _libraryManager.GetItemList(query)
            .OrderBy(i => i.SortName ?? i.Name, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .ToList();
    }

    private async Task<List<BaseItem>> QueryCollectionsCarouselAsync(User user, int limit)
    {
        var items = new Dictionary<Guid, BaseItem>();

        var collectionsFolder = await _collectionManager.GetCollectionsFolder(false).ConfigureAwait(false);
        if (collectionsFolder is not null)
        {
            foreach (var boxSet in collectionsFolder.GetChildren(user, true, null).OfType<BoxSet>())
            {
                items[boxSet.Id] = boxSet;
            }
        }

        // Also query BoxSet items without My Media TopParentId filtering so collections remain
        // accessible in this section even when the Collections folder is hidden from My Media.
        // BoxSet.IsVisible(user) still enforces library access and parental rating restrictions.
        foreach (var boxSet in _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.BoxSet],
            Recursive = true
        }).OfType<BoxSet>())
        {
            if (boxSet.IsVisible(user))
            {
                items[boxSet.Id] = boxSet;
            }
        }

        return items.Values
            .OrderBy(i => i.SortName ?? i.Name, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .ToList();
    }

    private List<BaseItem> QueryPlaylistsCarousel(User user, int limit)
    {
        // Query without My Media TopParentId filtering so playlists remain accessible in this
        // section even when the Playlists folder is hidden from My Media.
        // Playlist.IsVisible(user) still enforces owner/sharing and parental rating restrictions.
        var query = new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Playlist],
            Recursive = true
        };

        return _libraryManager.GetItemList(query)
            .OfType<Playlist>()
            .Where(p => p.IsVisible(user))
            .OrderBy(i => i.SortName ?? i.Name, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .Cast<BaseItem>()
            .ToList();
    }

    private List<BaseItem> QueryContinueReadingCarousel(User user, HomeSectionConfigDto section, int limit)
    {
        var books = _libraryManager.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = [BaseItemKind.Book, BaseItemKind.AudioBook],
            Recursive = true,
            ParentId = section.LibraryId ?? Guid.Empty
        });

        var entries = new List<(BaseItem Item, DateTime Activity, string GroupKey, bool IsInProgress)>();
        var seenGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var byGroup = books.GroupBy(GetBookGroupKey, StringComparer.OrdinalIgnoreCase);

        foreach (var group in byGroup)
        {
            var ordered = group
                .OrderBy(b => b.ParentIndexNumber ?? int.MaxValue)
                .ThenBy(b => b.IndexNumber ?? int.MaxValue)
                .ThenBy(b => b.SortName ?? b.Name ?? string.Empty, NaturalStringComparer.Instance)
                .ToList();

            var inProgress = ordered
                .Select(b => (Book: b, Data: _userDataManager.GetUserData(user, b)))
                .Where(x => x.Data is not null && !x.Data.Played && x.Data.PlaybackPositionTicks > 0)
                .OrderByDescending(x => x.Data!.LastPlayedDate ?? DateTime.MinValue)
                .FirstOrDefault();

            if (inProgress.Book is not null && seenGroups.Add(group.Key))
            {
                entries.Add((inProgress.Book, inProgress.Data!.LastPlayedDate ?? inProgress.Book.DateCreated, group.Key, true));
                continue;
            }

            // Fold Next Up: if at least one volume/chapter is finished, surface the next unread one.
            var lastPlayed = ordered
                .Select(b => (Book: b, Data: _userDataManager.GetUserData(user, b)))
                .Where(x => x.Data is not null && x.Data.Played)
                .OrderByDescending(x => x.Data!.LastPlayedDate ?? DateTime.MinValue)
                .FirstOrDefault();

            if (lastPlayed.Book is not null && seenGroups.Add(group.Key))
            {
                var lastIdx = ordered.IndexOf(lastPlayed.Book);
                var nextUnread = ordered
                    .Skip(lastIdx + 1)
                    .FirstOrDefault(b =>
                    {
                        var d = _userDataManager.GetUserData(user, b);
                        return d is null || !d.Played;
                    }) ?? ordered.FirstOrDefault(b =>
                    {
                        var d = _userDataManager.GetUserData(user, b);
                        return d is null || !d.Played;
                    });

                if (nextUnread is not null)
                {
                    entries.Add((nextUnread, lastPlayed.Data!.LastPlayedDate ?? lastPlayed.Book.DateCreated, group.Key, false));
                }
            }
        }

        return entries
            .OrderByDescending(x => x.Activity)
            .ThenByDescending(x => x.IsInProgress)
            .Select(x => x.Item)
            .Take(limit)
            .ToList();
    }

    private List<BaseItem> QueryContinueListeningCarousel(User user, HomeSectionConfigDto section, int limit)
    {
        var audioItems = _libraryManager.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = [BaseItemKind.AudioBook, BaseItemKind.Audio],
            Recursive = true,
            ParentId = section.LibraryId ?? Guid.Empty
        });

        var entries = new List<(BaseItem Item, DateTime Activity, bool IsInProgress)>();
        var seenGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var group in audioItems.GroupBy(a => a.ParentId != Guid.Empty ? a.ParentId.ToString("N") : a.Id.ToString("N")))
        {
            var ordered = group
                .OrderBy(a => a.ParentIndexNumber ?? int.MaxValue)
                .ThenBy(a => a.IndexNumber ?? int.MaxValue)
                .ThenBy(a => a.SortName ?? a.Name ?? string.Empty, NaturalStringComparer.Instance)
                .ToList();

            var inProgress = ordered
                .Select(a => (Item: a, Data: _userDataManager.GetUserData(user, a)))
                .Where(x => x.Data is not null && !x.Data.Played && x.Data.PlaybackPositionTicks > 0)
                .OrderByDescending(x => x.Data!.LastPlayedDate ?? DateTime.MinValue)
                .FirstOrDefault();

            if (inProgress.Item is not null && seenGroups.Add(group.Key))
            {
                entries.Add((inProgress.Item, inProgress.Data!.LastPlayedDate ?? inProgress.Item.DateCreated, true));
                continue;
            }

            if (ordered.Count > 1)
            {
                var lastPlayed = ordered
                    .Select(a => (Item: a, Data: _userDataManager.GetUserData(user, a)))
                    .Where(x => x.Data is not null && x.Data.Played)
                    .OrderByDescending(x => x.Data!.LastPlayedDate ?? DateTime.MinValue)
                    .FirstOrDefault();

                if (lastPlayed.Item is not null && seenGroups.Add(group.Key))
                {
                    var lastIdx = ordered.IndexOf(lastPlayed.Item);
                    var nextUnplayed = ordered
                        .Skip(lastIdx + 1)
                        .FirstOrDefault(a =>
                        {
                            var d = _userDataManager.GetUserData(user, a);
                            return d is null || !d.Played;
                        });
                    if (nextUnplayed is not null)
                    {
                        entries.Add((nextUnplayed, lastPlayed.Data!.LastPlayedDate ?? lastPlayed.Item.DateCreated, false));
                    }
                }
            }
        }

        return entries
            .OrderByDescending(x => x.Activity)
            .ThenByDescending(x => x.IsInProgress)
            .Select(x => x.Item)
            .Take(limit)
            .ToList();
    }

    private List<BaseItem> QueryLatestAdded(User user, HomeSectionConfigDto section, int limit)
    {
        var query = new InternalItemsQuery(user)
        {
            Recursive = true,
            IncludeItemTypes = section.LibraryId.HasValue ? [] : ResolveItemTypes(section.MediaFilter),
            ParentId = section.LibraryId ?? Guid.Empty,
            OrderBy = [(ItemSortBy.DateCreated, SortOrder.Descending)]
        };

        return _libraryManager.GetItemList(query).Take(limit).ToList();
    }

    private List<BaseItem> QueryContinueWatching(User user, HomeSectionConfigDto section, int limit)
    {
        var entries = new List<(BaseItem Item, DateTime Activity, bool IsInProgress)>();
        var seenSeriesIds = new HashSet<Guid>();

        // 1. Resumable (in-progress) Movies, Episodes, and Videos take priority (1 card per TV series).
        var resumable = _libraryManager.GetItemList(new InternalItemsQuery(user)
        {
            Recursive = true,
            IsResumable = true,
            ParentId = section.LibraryId ?? Guid.Empty,
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Episode, BaseItemKind.Video],
            OrderBy = [(ItemSortBy.DatePlayed, SortOrder.Descending)]
        });

        foreach (var item in resumable)
        {
            if (item is MediaBrowser.Controller.Entities.TV.Episode ep && ep.SeriesId != Guid.Empty)
            {
                if (!seenSeriesIds.Add(ep.SeriesId))
                {
                    continue;
                }
            }

            var data = _userDataManager.GetUserData(user, item);
            entries.Add((item, data?.LastPlayedDate ?? item.DateCreated, true));
        }

        // 2. Fold Next Up: for recently watched TV series with no in-progress episode, surface the next unwatched episode.
        var playedEpisodes = _libraryManager.GetItemList(new InternalItemsQuery(user)
        {
            Recursive = true,
            IsPlayed = true,
            ParentId = section.LibraryId ?? Guid.Empty,
            IncludeItemTypes = [BaseItemKind.Episode],
            OrderBy = [(ItemSortBy.DatePlayed, SortOrder.Descending)]
        }).OfType<MediaBrowser.Controller.Entities.TV.Episode>().Take(80);

        foreach (var playedEp in playedEpisodes)
        {
            if (playedEp.SeriesId == Guid.Empty || !seenSeriesIds.Add(playedEp.SeriesId))
            {
                continue;
            }

            var lastPlayedData = _userDataManager.GetUserData(user, playedEp);
            var seriesEpisodes = _libraryManager.GetItemList(new InternalItemsQuery(user)
            {
                Recursive = true,
                IncludeItemTypes = [BaseItemKind.Episode],
                AncestorIds = [playedEp.SeriesId],
                OrderBy = [(ItemSortBy.ParentIndexNumber, SortOrder.Ascending), (ItemSortBy.IndexNumber, SortOrder.Ascending)]
            }).OfType<MediaBrowser.Controller.Entities.TV.Episode>().ToList();

            var lastIdx = seriesEpisodes.FindIndex(e => e.Id == playedEp.Id);
            var nextUnwatched = seriesEpisodes
                .Skip(lastIdx >= 0 ? lastIdx + 1 : 0)
                .FirstOrDefault(e =>
                {
                    var d = _userDataManager.GetUserData(user, e);
                    return d is null || !d.Played;
                });

            if (nextUnwatched is not null)
            {
                entries.Add((nextUnwatched, lastPlayedData?.LastPlayedDate ?? playedEp.DateCreated, false));
            }
        }

        return entries
            .OrderByDescending(x => x.Activity)
            .ThenByDescending(x => x.IsInProgress)
            .Select(x => x.Item)
            .Take(limit)
            .ToList();
    }

    private static string GetBookGroupKey(BaseItem item)
    {
        if (item is MediaBrowser.Controller.Entities.Book book && !string.IsNullOrWhiteSpace(book.SeriesName))
        {
            return $"series:{book.SeriesName.Trim()}";
        }

        return item.ParentId != Guid.Empty ? $"parent:{item.ParentId:N}" : $"item:{item.Id:N}";
    }

    private sealed class NaturalStringComparer : IComparer<string>
    {
        public static readonly NaturalStringComparer Instance = new();

        public int Compare(string? x, string? y)
        {
            var a = x ?? string.Empty;
            var b = y ?? string.Empty;
            int ia = 0, ib = 0;

            while (ia < a.Length && ib < b.Length)
            {
                if (char.IsDigit(a[ia]) && char.IsDigit(b[ib]))
                {
                    var startA = ia;
                    while (ia < a.Length && char.IsDigit(a[ia])) ia++;
                    var startB = ib;
                    while (ib < b.Length && char.IsDigit(b[ib])) ib++;

                    var numA = a[startA..ia].TrimStart('0');
                    var numB = b[startB..ib].TrimStart('0');
                    if (numA.Length != numB.Length)
                    {
                        return numA.Length.CompareTo(numB.Length);
                    }

                    var cmp = string.CompareOrdinal(numA, numB);
                    if (cmp != 0)
                    {
                        return cmp;
                    }
                }
                else
                {
                    var cmp = char.ToUpperInvariant(a[ia]).CompareTo(char.ToUpperInvariant(b[ib]));
                    if (cmp != 0)
                    {
                        return cmp;
                    }

                    ia++;
                    ib++;
                }
            }

            return a.Length.CompareTo(b.Length);
        }
    }

    private static BaseItemKind[] ResolveItemTypes(string? mediaFilter)
    {
        return (mediaFilter?.ToLowerInvariant()) switch
        {
            "movies" => [BaseItemKind.Movie],
            "shows" => [BaseItemKind.Series],
            "episodes" => [BaseItemKind.Episode],
            "books" => [BaseItemKind.Book, BaseItemKind.AudioBook],
            "music" => [BaseItemKind.MusicAlbum, BaseItemKind.Audio],
            _ => [BaseItemKind.Movie, BaseItemKind.Series, BaseItemKind.Book, BaseItemKind.AudioBook, BaseItemKind.MusicAlbum]
        };
    }
}
