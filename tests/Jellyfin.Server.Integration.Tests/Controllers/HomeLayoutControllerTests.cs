using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Jellyfin.Api.Models.UserDtos;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Extensions.Json;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Playlists;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.HomeLayout;
using MediaBrowser.Model.Querying;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Jellyfin.Server.Integration.Tests.Controllers;

public sealed class HomeLayoutControllerTests : IClassFixture<JellyfinApplicationFactory>
{
    private readonly JellyfinApplicationFactory _factory;
    private readonly JsonSerializerOptions _jsonOptions = JsonDefaults.Options;
    private static string? _adminToken;

    public HomeLayoutControllerTests(JellyfinApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task HomeLayout_PremiereDateSorting_GenreFiltering_UserIsolation_AndReset()
    {
        var ct = TestContext.Current.CancellationToken;
        var adminClient = _factory.CreateClient();
        var adminToken = _adminToken ??= await AuthHelper.CompleteStartupAsync(adminClient);
        adminClient.DefaultRequestHeaders.AddAuthHeader(adminToken);

        var libraryManager = _factory.Services.GetRequiredService<ILibraryManager>();
        var userManager = _factory.Services.GetRequiredService<IUserManager>();

        // Seed 3 movies where DateCreated order is opposite of PremiereDate order
        var olderPremiereAddedLast = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Classic SciFi",
            Path = $"/test-movies/classic-{Guid.NewGuid():N}.mkv",
            PresentationUniqueKey = Guid.NewGuid().ToString("N"),
            PremiereDate = new DateTime(1999, 3, 31, 0, 0, 0, DateTimeKind.Utc),
            DateCreated = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
            Genres = ["SciFiTest"],
            ParentId = libraryManager.RootFolder.Id
        };
        olderPremiereAddedLast.SetParent(libraryManager.RootFolder);
        libraryManager.CreateItem(olderPremiereAddedLast, libraryManager.RootFolder);

        var newerPremiereAddedFirst = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Brand New SciFi",
            Path = $"/test-movies/brandnew-{Guid.NewGuid():N}.mkv",
            PresentationUniqueKey = Guid.NewGuid().ToString("N"),
            PremiereDate = new DateTime(2026, 10, 15, 0, 0, 0, DateTimeKind.Utc),
            DateCreated = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            Genres = ["SciFiTest"],
            ParentId = libraryManager.RootFolder.Id
        };
        newerPremiereAddedFirst.SetParent(libraryManager.RootFolder);
        libraryManager.CreateItem(newerPremiereAddedFirst, libraryManager.RootFolder);

        var noPremiereComedy = new Movie
        {
            Id = Guid.NewGuid(),
            Name = "Undated Comedy",
            Path = $"/test-movies/undated-{Guid.NewGuid():N}.mkv",
            PresentationUniqueKey = Guid.NewGuid().ToString("N"),
            PremiereDate = null,
            ProductionYear = null,
            DateCreated = new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc),
            Genres = ["ComedyTest"],
            ParentId = libraryManager.RootFolder.Id
        };
        noPremiereComedy.SetParent(libraryManager.RootFolder);
        libraryManager.CreateItem(noPremiereComedy, libraryManager.RootFolder);

        // Save custom layout for admin
        var customLayout = new HomeLayoutDto
        {
            Version = 1,
            Sections =
            [
                new HomeSectionConfigDto
                {
                    Id = "rel-movies",
                    Kind = HomeCarouselKind.RecentlyReleasedMovies,
                    Title = "Recently Released Movies",
                    Visible = true,
                    Order = 0,
                    Limit = 10,
                    LibraryId = libraryManager.RootFolder.Id
                },
                new HomeSectionConfigDto
                {
                    Id = "genre-scifi",
                    Kind = HomeCarouselKind.Genre,
                    Title = "Sci-Fi Movies",
                    Visible = true,
                    Order = 1,
                    Limit = 10,
                    Genre = "SciFiTest",
                    MediaFilter = "movies",
                    SortBy = "premiereDate",
                    LibraryId = libraryManager.RootFolder.Id
                },
                new HomeSectionConfigDto
                {
                    Id = "genre-empty",
                    Kind = HomeCarouselKind.Genre,
                    Title = "Empty Genre",
                    Visible = true,
                    Order = 2,
                    Limit = 10,
                    Genre = "NonExistentGenreXYZ",
                    MediaFilter = "movies",
                    LibraryId = libraryManager.RootFolder.Id
                }
            ]
        };

        using var putRes = await adminClient.PutAsJsonAsync("HomeLayout", customLayout, _jsonOptions, ct);
        Assert.Equal(HttpStatusCode.OK, putRes.StatusCode);
        var saved = await putRes.Content.ReadFromJsonAsync<HomeLayoutDto>(_jsonOptions, ct);
        Assert.NotNull(saved);
        Assert.True(saved!.HasCustomLayout);
        Assert.Equal(3, saved.Sections.Count);

        // Verify Recently Released Movies sorts by PremiereDate descending, undated last
        using var relRes = await adminClient.GetAsync("HomeLayout/Sections/rel-movies/Items", ct);
        Assert.Equal(HttpStatusCode.OK, relRes.StatusCode);
        var relResult = await relRes.Content.ReadFromJsonAsync<QueryResult<BaseItemDto>>(_jsonOptions, ct);
        Assert.NotNull(relResult);
        var relItems = relResult!.Items.Where(i => i.Name is "Brand New SciFi" or "Classic SciFi" or "Undated Comedy").ToList();
        Assert.Equal(["Brand New SciFi", "Classic SciFi", "Undated Comedy"], relItems.Select(i => i.Name).ToArray());

        // Verify Custom Genre carousel filters strictly to SciFiTest
        using var genreRes = await adminClient.GetAsync("HomeLayout/Sections/genre-scifi/Items", ct);
        Assert.Equal(HttpStatusCode.OK, genreRes.StatusCode);
        var genreResult = await genreRes.Content.ReadFromJsonAsync<QueryResult<BaseItemDto>>(_jsonOptions, ct);
        Assert.NotNull(genreResult);
        Assert.Equal(["Brand New SciFi", "Classic SciFi"], genreResult!.Items.Select(i => i.Name).ToArray());

        // Verify empty carousel returns 0 items cleanly
        using var emptyRes = await adminClient.GetAsync("HomeLayout/Sections/genre-empty/Items", ct);
        Assert.Equal(HttpStatusCode.OK, emptyRes.StatusCode);
        var emptyResult = await emptyRes.Content.ReadFromJsonAsync<QueryResult<BaseItemDto>>(_jsonOptions, ct);
        Assert.NotNull(emptyResult);
        Assert.Empty(emptyResult!.Items);

        // Verify per-user isolation: a second user still sees defaults
        var otherUserName = "homeiso_" + Guid.NewGuid().ToString("N")[..8];
        var otherUser = await userManager.CreateUserAsync(otherUserName);
        using var pwRes = await adminClient.PostAsJsonAsync(
            $"Users/{otherUser.Id:N}/Password",
            new { NewPw = "TestPass123!" },
            _jsonOptions,
            ct);
        Assert.Equal(HttpStatusCode.NoContent, pwRes.StatusCode);

        var otherClient = _factory.CreateClient();
        using var authReq = new HttpRequestMessage(HttpMethod.Post, "/Users/AuthenticateByName");
        authReq.Headers.TryAddWithoutValidation(AuthHelper.AuthHeaderName, AuthHelper.DummyAuthHeader);
        authReq.Content = JsonContent.Create(
            new AuthenticateUserByName { Username = otherUserName, Pw = "TestPass123!" },
            options: _jsonOptions);
        using var authRes = await otherClient.SendAsync(authReq, ct);
        authRes.EnsureSuccessStatusCode();
        var authJson = await authRes.Content.ReadFromJsonAsync<JsonElement>(_jsonOptions, ct);
        otherClient.DefaultRequestHeaders.AddAuthHeader(authJson.GetProperty("AccessToken").GetString()!);

        using var otherLayoutRes = await otherClient.GetAsync("HomeLayout", ct);
        Assert.Equal(HttpStatusCode.OK, otherLayoutRes.StatusCode);
        var otherLayout = await otherLayoutRes.Content.ReadFromJsonAsync<HomeLayoutDto>(_jsonOptions, ct);
        Assert.NotNull(otherLayout);
        Assert.False(otherLayout!.HasCustomLayout);
        Assert.Equal(3, otherLayout.Sections.Count);
        Assert.DoesNotContain(otherLayout.Sections, s => s.Kind == HomeCarouselKind.NextUp);

        // Reset restores defaults for admin
        using var resetRes = await adminClient.PostAsync("HomeLayout/Reset", null, ct);
        Assert.Equal(HttpStatusCode.OK, resetRes.StatusCode);
        var resetLayout = await resetRes.Content.ReadFromJsonAsync<HomeLayoutDto>(_jsonOptions, ct);
        Assert.NotNull(resetLayout);
        Assert.False(resetLayout!.HasCustomLayout);
        Assert.Equal(3, resetLayout.Sections.Count);
        Assert.DoesNotContain(resetLayout.Sections, s => s.Kind == HomeCarouselKind.NextUp);
    }

    [Fact]
    public async Task HomeLayout_HidingMyMediaFolder_KeepsItAccessibleViaIncludeHidden()
    {
        var ct = TestContext.Current.CancellationToken;
        var adminClient = _factory.CreateClient();
        var adminToken = _adminToken ??= await AuthHelper.CompleteStartupAsync(adminClient);
        adminClient.DefaultRequestHeaders.AddAuthHeader(adminToken);

        using var initialRes = await adminClient.GetAsync("HomeLayout", ct);
        Assert.Equal(HttpStatusCode.OK, initialRes.StatusCode);
        var layout = await initialRes.Content.ReadFromJsonAsync<HomeLayoutDto>(_jsonOptions, ct);
        Assert.NotNull(layout);

        if (layout!.MyMedia.Count > 0)
        {
            var hiddenId = layout.MyMedia[0].Id;
            layout.MyMedia[0].Visible = false;

            using var saveRes = await adminClient.PutAsJsonAsync("HomeLayout", layout, _jsonOptions, ct);
            Assert.Equal(HttpStatusCode.OK, saveRes.StatusCode);

            using var visibleViewsRes = await adminClient.GetAsync("UserViews", ct);
            visibleViewsRes.EnsureSuccessStatusCode();
            var visibleViews = await visibleViewsRes.Content.ReadFromJsonAsync<QueryResult<BaseItemDto>>(_jsonOptions, ct);
            Assert.DoesNotContain(visibleViews!.Items, v => v.Id.Equals(hiddenId));

            using var allViewsRes = await adminClient.GetAsync("UserViews?includeHidden=true", ct);
            allViewsRes.EnsureSuccessStatusCode();
            var allViews = await allViewsRes.Content.ReadFromJsonAsync<QueryResult<BaseItemDto>>(_jsonOptions, ct);
            Assert.Contains(allViews!.Items, v => v.Id.Equals(hiddenId));

            // Reset cleanly
            using var resetRes = await adminClient.PostAsync("HomeLayout/Reset", null, ct);
            Assert.Equal(HttpStatusCode.OK, resetRes.StatusCode);
        }
    }

    [Fact]
    public async Task DisplayPreferences_CustomHomeSectionAndGenreKeys_RoundTripSafely_AndDirectQueryWorks()
    {
        var ct = TestContext.Current.CancellationToken;
        var adminClient = _factory.CreateClient();
        var adminToken = _adminToken ??= await AuthHelper.CompleteStartupAsync(adminClient);
        adminClient.DefaultRequestHeaders.AddAuthHeader(adminToken);

        var adminDto = await AuthHelper.GetUserDtoAsync(adminClient);

        // Save custom section kind + auxiliary genre keys through the standard DisplayPreferences endpoint
        var prefsDto = new DisplayPreferencesDto
        {
            Id = "usersettings",
            Client = "emby",
            CustomPrefs = new Dictionary<string, string?>
            {
                ["homesection0"] = "recentlyreleasedmovies",
                ["homesection1"] = "genre",
                ["homesection1-genre"] = "SciFiTest",
                ["homesection1-media"] = "movies",
                ["homesection1-sort"] = "premiereDate",
                ["homesection1-title"] = "Sci-Fi Picks"
            }
        };

        using var postRes = await adminClient.PostAsJsonAsync(
            $"DisplayPreferences/usersettings?userId={adminDto.Id:N}&client=emby",
            prefsDto,
            _jsonOptions,
            ct);
        Assert.Equal(HttpStatusCode.NoContent, postRes.StatusCode);

        // Read back and verify both custom section overrides and auxiliary keys round-trip verbatim
        using var getRes = await adminClient.GetAsync(
            $"DisplayPreferences/usersettings?userId={adminDto.Id:N}&client=emby",
            ct);
        Assert.Equal(HttpStatusCode.OK, getRes.StatusCode);
        var loaded = await getRes.Content.ReadFromJsonAsync<DisplayPreferencesDto>(_jsonOptions, ct);
        Assert.NotNull(loaded);
        Assert.Equal("recentlyreleasedmovies", loaded!.CustomPrefs["homesection0"]);
        Assert.Equal("genre", loaded.CustomPrefs["homesection1"]);
        Assert.Equal("SciFiTest", loaded.CustomPrefs["homesection1-genre"]);
        Assert.Equal("movies", loaded.CustomPrefs["homesection1-media"]);
        Assert.Equal("premiereDate", loaded.CustomPrefs["homesection1-sort"]);
        Assert.Equal("Sci-Fi Picks", loaded.CustomPrefs["homesection1-title"]);

        // Verify direct /HomeLayout/Query endpoint works without requiring a saved HomeLayout entry
        using var queryRes = await adminClient.GetAsync("HomeLayout/Query?kind=RecentlyReleasedMovies&limit=5", ct);
        Assert.Equal(HttpStatusCode.OK, queryRes.StatusCode);

        // Save DisplayPreferences a second time and confirm HomeSection rows do not duplicate in SQLite
        using var postRes2 = await adminClient.PostAsJsonAsync(
            $"DisplayPreferences/usersettings?userId={adminDto.Id:N}&client=emby",
            prefsDto,
            _jsonOptions,
            ct);
        Assert.Equal(HttpStatusCode.NoContent, postRes2.StatusCode);

        var dbContextFactory = _factory.Services.GetRequiredService<IDbContextFactory<JellyfinDbContext>>();
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(ct);
        var displayPrefsRow = await dbContext.DisplayPreferences
            .AsNoTracking()
            .FirstAsync(dp => dp.UserId.Equals(adminDto.Id) && dp.Client == "emby", ct);
        var sectionOrders = await dbContext.Set<HomeSection>()
            .AsNoTracking()
            .Where(hs => hs.DisplayPreferencesId == displayPrefsRow.Id)
            .Select(hs => hs.Order)
            .ToListAsync(ct);
        Assert.Equal(sectionOrders.Distinct().Count(), sectionOrders.Count);
    }

    [Fact]
    public async Task HomeLayout_QueryAllNewSections_ReturnsCollectionsPlaylistsFavoritesAndTv()
    {
        var ct = TestContext.Current.CancellationToken;
        var adminClient = _factory.CreateClient();
        var adminToken = _adminToken ??= await AuthHelper.CompleteStartupAsync(adminClient);
        adminClient.DefaultRequestHeaders.AddAuthHeader(adminToken);

        var libraryManager = _factory.Services.GetRequiredService<ILibraryManager>();
        var adminDto = await AuthHelper.GetUserDtoAsync(adminClient);

        // Seed a BoxSet (Collection), a Playlist, a favorited Movie, a Series, and an Episode
        var appPaths = _factory.Services.GetRequiredService<IApplicationPaths>();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var boxSetName = $"TestCollection-{suffix}";
        var boxSet = new BoxSet
        {
            Id = Guid.NewGuid(),
            Name = boxSetName,
            Path = System.IO.Path.Combine(appPaths.DataPath, "collections", $"{boxSetName} [boxset]"),
            PresentationUniqueKey = Guid.NewGuid().ToString("N"),
            ParentId = libraryManager.RootFolder.Id
        };
        boxSet.SetParent(libraryManager.RootFolder);
        libraryManager.CreateItem(boxSet, libraryManager.RootFolder);

        var playlistName = $"TestPlaylist-{suffix}";
        var playlist = new Playlist
        {
            Id = Guid.NewGuid(),
            Name = playlistName,
            Path = $"/test-playlists/{playlistName} [playlist]",
            PresentationUniqueKey = Guid.NewGuid().ToString("N"),
            OwnerUserId = adminDto.Id,
            OpenAccess = true,
            ParentId = libraryManager.RootFolder.Id
        };
        playlist.SetParent(libraryManager.RootFolder);
        libraryManager.CreateItem(playlist, libraryManager.RootFolder);

        var favMovieName = $"FavMovie-{suffix}";
        var favMovie = new Movie
        {
            Id = Guid.NewGuid(),
            Name = favMovieName,
            Path = $"/test-movies/{favMovieName}.mkv",
            PresentationUniqueKey = Guid.NewGuid().ToString("N"),
            PremiereDate = new DateTime(2025, 5, 1, 0, 0, 0, DateTimeKind.Utc),
            ParentId = libraryManager.RootFolder.Id
        };
        favMovie.SetParent(libraryManager.RootFolder);
        libraryManager.CreateItem(favMovie, libraryManager.RootFolder);

        using var favRes = await adminClient.PostAsync($"UserFavoriteItems/{favMovie.Id:N}?userId={adminDto.Id:N}", null, ct);
        Assert.Equal(HttpStatusCode.OK, favRes.StatusCode);

        var seriesOldName = $"OldShow-{suffix}";
        var seriesOld = new Series
        {
            Id = Guid.NewGuid(),
            Name = seriesOldName,
            Path = $"/test-tv/{seriesOldName}",
            PresentationUniqueKey = Guid.NewGuid().ToString("N"),
            PremiereDate = new DateTime(2015, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            DateCreated = new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc),
            ParentId = libraryManager.RootFolder.Id
        };
        seriesOld.SetParent(libraryManager.RootFolder);
        libraryManager.CreateItem(seriesOld, libraryManager.RootFolder);

        var seriesNewName = $"NewShow-{suffix}";
        var seriesNew = new Series
        {
            Id = Guid.NewGuid(),
            Name = seriesNewName,
            Path = $"/test-tv/{seriesNewName}",
            PresentationUniqueKey = Guid.NewGuid().ToString("N"),
            PremiereDate = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc),
            DateCreated = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            ParentId = libraryManager.RootFolder.Id
        };
        seriesNew.SetParent(libraryManager.RootFolder);
        libraryManager.CreateItem(seriesNew, libraryManager.RootFolder);

        var episodeName = $"NewEpisode-{suffix}";
        var episode = new Episode
        {
            Id = Guid.NewGuid(),
            Name = episodeName,
            Path = $"/test-tv/{seriesNewName}/{episodeName}.mkv",
            PresentationUniqueKey = Guid.NewGuid().ToString("N"),
            PremiereDate = new DateTime(2026, 11, 2, 0, 0, 0, DateTimeKind.Utc),
            SeriesId = seriesNew.Id,
            SeriesName = seriesNewName,
            ParentId = seriesNew.Id
        };
        episode.SetParent(seriesNew);
        libraryManager.CreateItem(episode, seriesNew);

        // Collections
        using var colRes = await adminClient.GetAsync("HomeLayout/Query?kind=Collections&limit=20", ct);
        Assert.Equal(HttpStatusCode.OK, colRes.StatusCode);
        var colResult = await colRes.Content.ReadFromJsonAsync<QueryResult<BaseItemDto>>(_jsonOptions, ct);
        Assert.NotNull(colResult);
        Assert.Contains(colResult!.Items, i => i.Name == boxSetName);

        // Playlists
        using var plRes = await adminClient.GetAsync("HomeLayout/Query?kind=Playlists&limit=20", ct);
        Assert.Equal(HttpStatusCode.OK, plRes.StatusCode);
        var plResult = await plRes.Content.ReadFromJsonAsync<QueryResult<BaseItemDto>>(_jsonOptions, ct);
        Assert.NotNull(plResult);
        Assert.Contains(plResult!.Items, i => i.Name == playlistName);

        // Favorites (All & Movies)
        using var favAllRes = await adminClient.GetAsync($"HomeLayout/Query?kind=Favorites&mediaFilter=all&limit=20&libraryId={libraryManager.RootFolder.Id:N}", ct);
        Assert.Equal(HttpStatusCode.OK, favAllRes.StatusCode);
        var favAll = await favAllRes.Content.ReadFromJsonAsync<QueryResult<BaseItemDto>>(_jsonOptions, ct);
        Assert.NotNull(favAll);
        Assert.Contains(favAll!.Items, i => i.Name == favMovieName);

        using var favMoviesRes = await adminClient.GetAsync($"HomeLayout/Query?kind=Favorites&mediaFilter=movies&limit=20&libraryId={libraryManager.RootFolder.Id:N}", ct);
        Assert.Equal(HttpStatusCode.OK, favMoviesRes.StatusCode);
        var favMovies = await favMoviesRes.Content.ReadFromJsonAsync<QueryResult<BaseItemDto>>(_jsonOptions, ct);
        Assert.NotNull(favMovies);
        Assert.Contains(favMovies!.Items, i => i.Name == favMovieName);

        // Recently Released TV (Shows) — newest premiere first
        using var showsRes = await adminClient.GetAsync($"HomeLayout/Query?kind=RecentlyReleasedTv&tvMode=shows&limit=20&libraryId={libraryManager.RootFolder.Id:N}", ct);
        Assert.Equal(HttpStatusCode.OK, showsRes.StatusCode);
        var shows = await showsRes.Content.ReadFromJsonAsync<QueryResult<BaseItemDto>>(_jsonOptions, ct);
        Assert.NotNull(shows);
        var orderedShows = shows!.Items.Where(i => i.Name == seriesNewName || i.Name == seriesOldName).Select(i => i.Name).ToArray();
        Assert.Equal([seriesNewName, seriesOldName], orderedShows);

        // Recently Released TV (Episodes)
        using var epRes = await adminClient.GetAsync($"HomeLayout/Query?kind=RecentlyReleasedTv&tvMode=episodes&limit=20&libraryId={libraryManager.RootFolder.Id:N}", ct);
        Assert.Equal(HttpStatusCode.OK, epRes.StatusCode);
        var eps = await epRes.Content.ReadFromJsonAsync<QueryResult<BaseItemDto>>(_jsonOptions, ct);
        Assert.NotNull(eps);
        Assert.Contains(eps!.Items, i => i.Name == episodeName);
    }
}
