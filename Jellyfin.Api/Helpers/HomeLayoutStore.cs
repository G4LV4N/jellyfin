using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Extensions;
using MediaBrowser.Common.Extensions;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.HomeLayout;
using MediaBrowser.Model.Library;

namespace Jellyfin.Api.Helpers;

/// <summary>
/// Stores and resolves per-user home page layouts inside Jellyfin's existing
/// <c>CustomItemDisplayPreferences</c> table with zero database migrations, while syncing
/// My Media order and visibility with <see cref="PreferenceKind.OrderedViews"/> and
/// <see cref="PreferenceKind.MyMediaExcludes"/>.
/// </summary>
public static class HomeLayoutStore
{
    private const string ClientKey = "home-layout";
    private const string PreferenceKey = "home-layout-json";
    private const int MinLimit = 1;
    private const int MaxLimit = 60;
    private const int DefaultLimit = 16;
    private static readonly Guid LayoutItemId = ClientKey.GetMD5();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    /// <summary>
    /// Creates the default home page sections matching Jellyfin's standard layout.
    /// </summary>
    /// <returns>The default list of sections.</returns>
    public static List<HomeSectionConfigDto> CreateDefaultSections()
    {
        return
        [
            new HomeSectionConfigDto
            {
                Id = "default-mymedia",
                Kind = HomeCarouselKind.MyMedia,
                Title = "My Media",
                Visible = true,
                Order = 0,
                Limit = 20
            },
            new HomeSectionConfigDto
            {
                Id = "default-continue-watching",
                Kind = HomeCarouselKind.ContinueWatching,
                Title = "Continue Watching",
                Visible = true,
                Order = 1,
                Limit = DefaultLimit
            },
            new HomeSectionConfigDto
            {
                Id = "default-latest",
                Kind = HomeCarouselKind.LatestAdded,
                Title = "Latest Added",
                Visible = true,
                Order = 2,
                Limit = DefaultLimit
            }
        ];
    }

    /// <summary>
    /// Loads the user's home layout merged with their current accessible My Media views.
    /// </summary>
    /// <param name="user">The authenticated user.</param>
    /// <param name="displayPreferencesManager">Display preferences store.</param>
    /// <param name="userViewManager">User view manager.</param>
    /// <returns>A resolved <see cref="HomeLayoutDto"/>.</returns>
    public static HomeLayoutDto Load(
        User user,
        IDisplayPreferencesManager displayPreferencesManager,
        IUserViewManager userViewManager)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(displayPreferencesManager);
        ArgumentNullException.ThrowIfNull(userViewManager);

        var saved = ReadSavedLayout(user.Id, displayPreferencesManager);
        var hasCustomLayout = saved is not null;

        var layout = saved ?? new HomeLayoutDto
        {
            Version = 1,
            HasCustomLayout = false,
            Sections = CreateDefaultSections()
        };

        layout.HasCustomLayout = hasCustomLayout;
        layout.Sections = NormalizeSections(layout.Sections.Count > 0 ? layout.Sections : CreateDefaultSections());
        layout.MyMedia = MergeMyMediaViews(user, userViewManager, layout.MyMedia);
        return layout;
    }

    /// <summary>
    /// Saves the user's custom layout and synchronizes My Media order/visibility with
    /// Jellyfin's built-in <see cref="PreferenceKind.OrderedViews"/> and
    /// <see cref="PreferenceKind.MyMediaExcludes"/> preferences.
    /// </summary>
    /// <param name="user">The authenticated user.</param>
    /// <param name="incoming">The layout submitted by the user.</param>
    /// <param name="displayPreferencesManager">Display preferences store.</param>
    /// <param name="userViewManager">User view manager.</param>
    /// <param name="userManager">User manager.</param>
    /// <returns>The normalized, persisted <see cref="HomeLayoutDto"/>.</returns>
    public static async Task<HomeLayoutDto> SaveAsync(
        User user,
        HomeLayoutDto incoming,
        IDisplayPreferencesManager displayPreferencesManager,
        IUserViewManager userViewManager,
        IUserManager userManager)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(incoming);
        ArgumentNullException.ThrowIfNull(displayPreferencesManager);
        ArgumentNullException.ThrowIfNull(userViewManager);
        ArgumentNullException.ThrowIfNull(userManager);

        var mergedMyMedia = MergeMyMediaViews(user, userViewManager, incoming.MyMedia, trustIncomingVisibility: true);
        var normalizedSections = NormalizeSections(incoming.Sections.Count > 0 ? incoming.Sections : CreateDefaultSections());

        var toPersist = new HomeLayoutDto
        {
            Version = 1,
            HasCustomLayout = true,
            MyMedia = mergedMyMedia,
            Sections = normalizedSections
        };

        var json = JsonSerializer.Serialize(toPersist, JsonOptions);
        var prefs = displayPreferencesManager.ListCustomItemDisplayPreferences(user.Id, LayoutItemId, ClientKey);
        prefs[PreferenceKey] = json;
        displayPreferencesManager.SetCustomItemDisplayPreferences(user.Id, LayoutItemId, ClientKey, prefs);

        var orderedViewIds = mergedMyMedia.OrderBy(m => m.Order).Select(m => m.Id).ToArray();
        var excludedViewIds = mergedMyMedia.Where(m => !m.Visible).Select(m => m.Id).ToArray();

        user.SetPreference(PreferenceKind.OrderedViews, orderedViewIds);
        user.SetPreference(PreferenceKind.MyMediaExcludes, excludedViewIds);
        await userManager.UpdateUserAsync(user).ConfigureAwait(false);

        return toPersist;
    }

    /// <summary>
    /// Clears the user's custom layout and restores My Media visibility/ordering defaults.
    /// </summary>
    /// <param name="user">The authenticated user.</param>
    /// <param name="displayPreferencesManager">Display preferences store.</param>
    /// <param name="userViewManager">User view manager.</param>
    /// <param name="userManager">User manager.</param>
    /// <returns>The freshly reset default <see cref="HomeLayoutDto"/>.</returns>
    public static async Task<HomeLayoutDto> ResetAsync(
        User user,
        IDisplayPreferencesManager displayPreferencesManager,
        IUserViewManager userViewManager,
        IUserManager userManager)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(displayPreferencesManager);
        ArgumentNullException.ThrowIfNull(userViewManager);
        ArgumentNullException.ThrowIfNull(userManager);

        var prefs = displayPreferencesManager.ListCustomItemDisplayPreferences(user.Id, LayoutItemId, ClientKey);
        prefs.Remove(PreferenceKey);
        displayPreferencesManager.SetCustomItemDisplayPreferences(user.Id, LayoutItemId, ClientKey, prefs);

        user.SetPreference(PreferenceKind.OrderedViews, Array.Empty<Guid>());
        user.SetPreference(PreferenceKind.MyMediaExcludes, Array.Empty<Guid>());
        await userManager.UpdateUserAsync(user).ConfigureAwait(false);

        return Load(user, displayPreferencesManager, userViewManager);
    }

    private static HomeLayoutDto? ReadSavedLayout(Guid userId, IDisplayPreferencesManager displayPreferencesManager)
    {
        var prefs = displayPreferencesManager.ListCustomItemDisplayPreferences(userId, LayoutItemId, ClientKey);
        if (!prefs.TryGetValue(PreferenceKey, out var rawJson) || string.IsNullOrWhiteSpace(rawJson))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<HomeLayoutDto>(rawJson, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static List<HomeSectionConfigDto> NormalizeSections(List<HomeSectionConfigDto> sections)
    {
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<HomeSectionConfigDto>(sections.Count);
        var hasContinueWatching = sections.Any(s => s is not null && s.Kind == HomeCarouselKind.ContinueWatching);
        var insertedContinueWatching = false;

        for (var i = 0; i < sections.Count; i++)
        {
            var s = sections[i];
            if (s is null)
            {
                continue;
            }

            // Migrate legacy standalone NextUp rows out cleanly while preserving user order.
            if (s.Kind == HomeCarouselKind.NextUp)
            {
                if (!hasContinueWatching && !insertedContinueWatching)
                {
                    insertedContinueWatching = true;
                    hasContinueWatching = true;
                    var migratedId = "default-continue-watching";
                    if (!seenIds.Add(migratedId))
                    {
                        migratedId = $"{migratedId}-{i}";
                        seenIds.Add(migratedId);
                    }

                    result.Add(new HomeSectionConfigDto
                    {
                        Id = migratedId,
                        Kind = HomeCarouselKind.ContinueWatching,
                        Title = "Continue Watching",
                        Visible = true,
                        Order = result.Count,
                        Limit = Math.Clamp(s.Limit <= 0 ? DefaultLimit : s.Limit, MinLimit, MaxLimit)
                    });
                }

                continue;
            }

            var id = string.IsNullOrWhiteSpace(s.Id)
                ? $"section-{Guid.NewGuid():N}"
                : s.Id.Trim();

            if (!seenIds.Add(id))
            {
                id = $"{id}-{i}";
                seenIds.Add(id);
            }

            result.Add(new HomeSectionConfigDto
            {
                Id = id,
                Kind = Enum.IsDefined(s.Kind) ? s.Kind : HomeCarouselKind.LatestAdded,
                Title = string.IsNullOrWhiteSpace(s.Title) ? GetDefaultTitle(s.Kind) : s.Title.Trim(),
                Visible = s.Visible,
                Order = result.Count,
                Limit = Math.Clamp(s.Limit <= 0 ? DefaultLimit : s.Limit, MinLimit, MaxLimit),
                LibraryId = s.LibraryId,
                Genre = string.IsNullOrWhiteSpace(s.Genre) ? null : s.Genre.Trim(),
                MediaFilter = string.IsNullOrWhiteSpace(s.MediaFilter) ? null : s.MediaFilter.Trim().ToLowerInvariant(),
                SortBy = string.IsNullOrWhiteSpace(s.SortBy) ? null : s.SortBy.Trim(),
                TvMode = string.Equals(s.TvMode, "shows", StringComparison.OrdinalIgnoreCase) ? "shows" : "episodes"
            });
        }

        return result;
    }

    private static List<HomeMyMediaItemDto> MergeMyMediaViews(
        User user,
        IUserViewManager userViewManager,
        List<HomeMyMediaItemDto>? preferredItems,
        bool trustIncomingVisibility = false)
    {
        var allViews = userViewManager.GetUserViews(new UserViewQuery
        {
            User = user,
            IncludeHidden = true
        });

        var excludedIds = user.GetPreferenceValues<Guid>(PreferenceKind.MyMediaExcludes).ToHashSet();
        var orderedIds = user.GetPreferenceValues<Guid>(PreferenceKind.OrderedViews).ToList();

        var preferredById = (preferredItems ?? [])
            .GroupBy(i => i.Id)
            .ToDictionary(g => g.Key, g => g.First());

        var merged = new List<HomeMyMediaItemDto>();
        foreach (var view in allViews)
        {
            var hasPref = preferredById.TryGetValue(view.Id, out var pref);
            var visible = trustIncomingVisibility && hasPref
                ? pref!.Visible
                : !excludedIds.Contains(view.Id);

            var sortKey = hasPref
                ? pref!.Order
                : orderedIds.IndexOf(view.Id) is >= 0 and var idx
                    ? idx
                    : int.MaxValue;

            var collectionType = view is IHasCollectionType hct
                ? hct.CollectionType?.ToString().ToLowerInvariant()
                : null;

            merged.Add(new HomeMyMediaItemDto
            {
                Id = view.Id,
                Name = view.Name ?? string.Empty,
                CollectionType = collectionType,
                Visible = visible,
                Order = sortKey
            });
        }

        var sorted = merged
            .OrderBy(i => i.Order)
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        for (var i = 0; i < sorted.Count; i++)
        {
            sorted[i].Order = i;
        }

        return sorted;
    }

    private static string GetDefaultTitle(HomeCarouselKind kind) => kind switch
    {
        HomeCarouselKind.MyMedia => "My Media",
        HomeCarouselKind.ContinueWatching => "Continue Watching",
        HomeCarouselKind.NextUp => "Next Up",
        HomeCarouselKind.LatestAdded => "Latest Added",
        HomeCarouselKind.RecentlyReleasedMovies => "Recently Released Movies",
        HomeCarouselKind.RecentlyReleasedTv => "Recently Released TV",
        HomeCarouselKind.Genre => "Genre",
        HomeCarouselKind.Favorites => "Favorites",
        HomeCarouselKind.Collections => "Collections",
        HomeCarouselKind.Playlists => "Playlists",
        HomeCarouselKind.ContinueReading => "Continue Reading",
        HomeCarouselKind.ContinueListening => "Continue Listening",
        _ => "Home Section"
    };
}
