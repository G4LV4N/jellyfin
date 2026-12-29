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
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Playlists;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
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

    [Fact]
    public async Task HomeLayout_NextUpMigration_PreservesContinueSections_WithoutDuplicates()
    {
        var ct = TestContext.Current.CancellationToken;
        var adminClient = _factory.CreateClient();
        var adminToken = _adminToken ??= await AuthHelper.CompleteStartupAsync(adminClient);
        adminClient.DefaultRequestHeaders.AddAuthHeader(adminToken);

        // Case 1: layout has NextUp, ContinueReading, ContinueListening (no ContinueWatching)
        var layoutWithNextUp = new HomeLayoutDto
        {
            Version = 1,
            Sections =
            [
                new HomeSectionConfigDto { Id = "s-nu", Kind = HomeCarouselKind.NextUp, Title = "Next Up", Visible = true, Order = 0, Limit = 12 },
                new HomeSectionConfigDto { Id = "s-cr", Kind = HomeCarouselKind.ContinueReading, Title = "Continue Reading", Visible = true, Order = 1, Limit = 12 },
                new HomeSectionConfigDto { Id = "s-cl", Kind = HomeCarouselKind.ContinueListening, Title = "Continue Listening", Visible = true, Order = 2, Limit = 12 }
            ]
        };

        using var put1 = await adminClient.PutAsJsonAsync("HomeLayout", layoutWithNextUp, _jsonOptions, ct);
        Assert.Equal(HttpStatusCode.OK, put1.StatusCode);
        var migrated1 = await put1.Content.ReadFromJsonAsync<HomeLayoutDto>(_jsonOptions, ct);
        Assert.NotNull(migrated1);
        Assert.DoesNotContain(migrated1!.Sections, s => s.Kind == HomeCarouselKind.NextUp);
        Assert.Equal(
            [HomeCarouselKind.ContinueWatching, HomeCarouselKind.ContinueReading, HomeCarouselKind.ContinueListening],
            migrated1.Sections.Select(s => s.Kind).ToArray());

        // Case 2: layout already has ContinueWatching AND NextUp — must not duplicate ContinueWatching
        var layoutWithBoth = new HomeLayoutDto
        {
            Version = 1,
            Sections =
            [
                new HomeSectionConfigDto { Id = "s-cw", Kind = HomeCarouselKind.ContinueWatching, Title = "Continue Watching", Visible = true, Order = 0, Limit = 12 },
                new HomeSectionConfigDto { Id = "s-nu", Kind = HomeCarouselKind.NextUp, Title = "Next Up", Visible = true, Order = 1, Limit = 12 },
                new HomeSectionConfigDto { Id = "s-cr", Kind = HomeCarouselKind.ContinueReading, Title = "Continue Reading", Visible = true, Order = 2, Limit = 12 },
                new HomeSectionConfigDto { Id = "s-cl", Kind = HomeCarouselKind.ContinueListening, Title = "Continue Listening", Visible = true, Order = 3, Limit = 12 }
            ]
        };

        using var put2 = await adminClient.PutAsJsonAsync("HomeLayout", layoutWithBoth, _jsonOptions, ct);
        Assert.Equal(HttpStatusCode.OK, put2.StatusCode);
        var migrated2 = await put2.Content.ReadFromJsonAsync<HomeLayoutDto>(_jsonOptions, ct);
        Assert.NotNull(migrated2);
        Assert.DoesNotContain(migrated2!.Sections, s => s.Kind == HomeCarouselKind.NextUp);
        Assert.Equal(1, migrated2.Sections.Count(s => s.Kind == HomeCarouselKind.ContinueWatching));
        Assert.Equal(
            [HomeCarouselKind.ContinueWatching, HomeCarouselKind.ContinueReading, HomeCarouselKind.ContinueListening],
            migrated2.Sections.Select(s => s.Kind).ToArray());

        // Reset cleanly
        using var resetRes = await adminClient.PostAsync("HomeLayout/Reset", null, ct);
        Assert.Equal(HttpStatusCode.OK, resetRes.StatusCode);
    }

    [Fact]
    public async Task HomeLayout_FoldedContinueWatchingReadingListening_ReturnInProgressAndNextUp_NoDuplicates()
    {
        var ct = TestContext.Current.CancellationToken;
        var adminClient = _factory.CreateClient();
        var adminToken = _adminToken ??= await AuthHelper.CompleteStartupAsync(adminClient);
        adminClient.DefaultRequestHeaders.AddAuthHeader(adminToken);

        var libraryManager = _factory.Services.GetRequiredService<ILibraryManager>();
        var userManager = _factory.Services.GetRequiredService<IUserManager>();
        var userDataManager = _factory.Services.GetRequiredService<IUserDataManager>();
        var adminDto = await AuthHelper.GetUserDtoAsync(adminClient);
        var adminUser = userManager.GetUserById(adminDto.Id)!;
        var suffix = Guid.NewGuid().ToString("N")[..8];

        // --- VIDEO: Series A (Ep1 in progress + Ep2 unplayed -> only Ep1), Series B (Ep1 played + Ep2 unplayed -> Ep2) ---
        var showA = new Series
        {
            Id = Guid.NewGuid(),
            Name = $"CWShowA-{suffix}",
            Path = $"/test-cw/{suffix}-showA",
            PresentationUniqueKey = Guid.NewGuid().ToString("N"),
            ParentId = libraryManager.RootFolder.Id
        };
        showA.SetParent(libraryManager.RootFolder);
        libraryManager.CreateItem(showA, libraryManager.RootFolder);

        var showAEp1 = new Episode
        {
            Id = Guid.NewGuid(),
            Name = $"CWShowA-E1-{suffix}",
            Path = $"/test-cw/{suffix}-showA/e1.mkv",
            PresentationUniqueKey = Guid.NewGuid().ToString("N"),
            SeriesId = showA.Id,
            SeriesName = showA.Name,
            ParentIndexNumber = 1,
            IndexNumber = 1,
            RunTimeTicks = 1000L * TimeSpan.TicksPerSecond,
            ParentId = showA.Id
        };
        showAEp1.SetParent(showA);
        libraryManager.CreateItem(showAEp1, showA);

        var showAEp2 = new Episode
        {
            Id = Guid.NewGuid(),
            Name = $"CWShowA-E2-{suffix}",
            Path = $"/test-cw/{suffix}-showA/e2.mkv",
            PresentationUniqueKey = Guid.NewGuid().ToString("N"),
            SeriesId = showA.Id,
            SeriesName = showA.Name,
            ParentIndexNumber = 1,
            IndexNumber = 2,
            RunTimeTicks = 1000L * TimeSpan.TicksPerSecond,
            ParentId = showA.Id
        };
        showAEp2.SetParent(showA);
        libraryManager.CreateItem(showAEp2, showA);

        var showAEp1Data = userDataManager.GetUserData(adminUser, showAEp1)!;
        showAEp1Data.PlaybackPositionTicks = 300L * TimeSpan.TicksPerSecond; // 30%
        showAEp1Data.LastPlayedDate = DateTime.UtcNow.AddMinutes(-2);
        userDataManager.SaveUserData(adminUser, showAEp1, showAEp1Data, UserDataSaveReason.PlaybackProgress, ct);

        var showB = new Series
        {
            Id = Guid.NewGuid(),
            Name = $"CWShowB-{suffix}",
            Path = $"/test-cw/{suffix}-showB",
            PresentationUniqueKey = Guid.NewGuid().ToString("N"),
            ParentId = libraryManager.RootFolder.Id
        };
        showB.SetParent(libraryManager.RootFolder);
        libraryManager.CreateItem(showB, libraryManager.RootFolder);

        var showBEp1 = new Episode
        {
            Id = Guid.NewGuid(),
            Name = $"CWShowB-E1-{suffix}",
            Path = $"/test-cw/{suffix}-showB/e1.mkv",
            PresentationUniqueKey = Guid.NewGuid().ToString("N"),
            SeriesId = showB.Id,
            SeriesName = showB.Name,
            ParentIndexNumber = 1,
            IndexNumber = 1,
            RunTimeTicks = 1000L * TimeSpan.TicksPerSecond,
            ParentId = showB.Id
        };
        showBEp1.SetParent(showB);
        libraryManager.CreateItem(showBEp1, showB);

        var showBEp2 = new Episode
        {
            Id = Guid.NewGuid(),
            Name = $"CWShowB-E2-{suffix}",
            Path = $"/test-cw/{suffix}-showB/e2.mkv",
            PresentationUniqueKey = Guid.NewGuid().ToString("N"),
            SeriesId = showB.Id,
            SeriesName = showB.Name,
            ParentIndexNumber = 1,
            IndexNumber = 2,
            RunTimeTicks = 1000L * TimeSpan.TicksPerSecond,
            ParentId = showB.Id
        };
        showBEp2.SetParent(showB);
        libraryManager.CreateItem(showBEp2, showB);

        var showBEp1Data = userDataManager.GetUserData(adminUser, showBEp1)!;
        showBEp1Data.Played = true;
        showBEp1Data.PlaybackPositionTicks = 0;
        showBEp1Data.LastPlayedDate = DateTime.UtcNow.AddMinutes(-1);
        userDataManager.SaveUserData(adminUser, showBEp1, showBEp1Data, UserDataSaveReason.TogglePlayed, ct);

        // --- BOOKS: Series A (Vol 1 in progress), Series B (Vol 1 read -> Vol 2 next) ---
        var bookA1 = new Book
        {
            Id = Guid.NewGuid(),
            Name = $"CRBookA-1-{suffix}",
            Path = $"/test-cr/{suffix}-bookA/v1.cbz",
            PresentationUniqueKey = Guid.NewGuid().ToString("N"),
            SeriesName = $"CRSeriesA-{suffix}",
            IndexNumber = 1,
            ParentId = libraryManager.RootFolder.Id
        };
        bookA1.SetParent(libraryManager.RootFolder);
        libraryManager.CreateItem(bookA1, libraryManager.RootFolder);

        var bookA1Data = userDataManager.GetUserData(adminUser, bookA1)!;
        bookA1Data.PlaybackPositionTicks = 50_000L; // page 5
        bookA1Data.LastPlayedDate = DateTime.UtcNow.AddMinutes(-2);
        userDataManager.SaveUserData(adminUser, bookA1, bookA1Data, UserDataSaveReason.PlaybackProgress, ct);

        var bookB1 = new Book
        {
            Id = Guid.NewGuid(),
            Name = $"CRBookB-1-{suffix}",
            Path = $"/test-cr/{suffix}-bookB/v1.cbz",
            PresentationUniqueKey = Guid.NewGuid().ToString("N"),
            SeriesName = $"CRSeriesB-{suffix}",
            IndexNumber = 1,
            ParentId = libraryManager.RootFolder.Id
        };
        bookB1.SetParent(libraryManager.RootFolder);
        libraryManager.CreateItem(bookB1, libraryManager.RootFolder);

        var bookB2 = new Book
        {
            Id = Guid.NewGuid(),
            Name = $"CRBookB-2-{suffix}",
            Path = $"/test-cr/{suffix}-bookB/v2.cbz",
            PresentationUniqueKey = Guid.NewGuid().ToString("N"),
            SeriesName = $"CRSeriesB-{suffix}",
            IndexNumber = 2,
            ParentId = libraryManager.RootFolder.Id
        };
        bookB2.SetParent(libraryManager.RootFolder);
        libraryManager.CreateItem(bookB2, libraryManager.RootFolder);

        var bookB1Data = userDataManager.GetUserData(adminUser, bookB1)!;
        bookB1Data.Played = true;
        bookB1Data.PlaybackPositionTicks = 0;
        bookB1Data.LastPlayedDate = DateTime.UtcNow.AddMinutes(-1);
        userDataManager.SaveUserData(adminUser, bookB1, bookB1Data, UserDataSaveReason.TogglePlayed, ct);

        // --- AUDIO: Album A (Track 1 played -> Track 2 next), Audiobook B (in progress) ---
        var albumA = new MusicAlbum
        {
            Id = Guid.NewGuid(),
            Name = $"CLAlbumA-{suffix}",
            Path = $"/test-cl/{suffix}-albumA",
            PresentationUniqueKey = Guid.NewGuid().ToString("N"),
            ParentId = libraryManager.RootFolder.Id
        };
        albumA.SetParent(libraryManager.RootFolder);
        libraryManager.CreateItem(albumA, libraryManager.RootFolder);

        var trackA1 = new MediaBrowser.Controller.Entities.Audio.Audio
        {
            Id = Guid.NewGuid(),
            Name = $"CLTrackA-1-{suffix}",
            Path = $"/test-cl/{suffix}-albumA/01.mp3",
            PresentationUniqueKey = Guid.NewGuid().ToString("N"),
            IndexNumber = 1,
            RunTimeTicks = 200L * TimeSpan.TicksPerSecond,
            ParentId = albumA.Id
        };
        trackA1.SetParent(albumA);
        libraryManager.CreateItem(trackA1, albumA);

        var trackA2 = new MediaBrowser.Controller.Entities.Audio.Audio
        {
            Id = Guid.NewGuid(),
            Name = $"CLTrackA-2-{suffix}",
            Path = $"/test-cl/{suffix}-albumA/02.mp3",
            PresentationUniqueKey = Guid.NewGuid().ToString("N"),
            IndexNumber = 2,
            RunTimeTicks = 200L * TimeSpan.TicksPerSecond,
            ParentId = albumA.Id
        };
        trackA2.SetParent(albumA);
        libraryManager.CreateItem(trackA2, albumA);

        var trackA1Data = userDataManager.GetUserData(adminUser, trackA1)!;
        trackA1Data.Played = true;
        trackA1Data.PlaybackPositionTicks = 0;
        trackA1Data.LastPlayedDate = DateTime.UtcNow.AddMinutes(-1);
        userDataManager.SaveUserData(adminUser, trackA1, trackA1Data, UserDataSaveReason.TogglePlayed, ct);

        var audioBookB = new AudioBook
        {
            Id = Guid.NewGuid(),
            Name = $"CLAudioBookB-{suffix}",
            Path = $"/test-cl/{suffix}-ab/book.m4b",
            PresentationUniqueKey = Guid.NewGuid().ToString("N"),
            RunTimeTicks = 3600L * TimeSpan.TicksPerSecond,
            ParentId = libraryManager.RootFolder.Id
        };
        audioBookB.SetParent(libraryManager.RootFolder);
        libraryManager.CreateItem(audioBookB, libraryManager.RootFolder);

        var audioBookBData = userDataManager.GetUserData(adminUser, audioBookB)!;
        audioBookBData.PlaybackPositionTicks = 600L * TimeSpan.TicksPerSecond;
        audioBookBData.LastPlayedDate = DateTime.UtcNow.AddMinutes(-2);
        userDataManager.SaveUserData(adminUser, audioBookB, audioBookBData, UserDataSaveReason.PlaybackProgress, ct);

        // Verify ContinueWatching
        using var cwRes = await adminClient.GetAsync($"HomeLayout/Query?kind=ContinueWatching&limit=30&libraryId={libraryManager.RootFolder.Id:N}", ct);
        Assert.Equal(HttpStatusCode.OK, cwRes.StatusCode);
        var cwResult = await cwRes.Content.ReadFromJsonAsync<QueryResult<BaseItemDto>>(_jsonOptions, ct);
        Assert.NotNull(cwResult);
        var cwNames = cwResult!.Items.Select(i => i.Name).Where(n => n is not null && n.Contains(suffix, StringComparison.Ordinal)).ToList();
        Assert.Contains(showAEp1.Name, cwNames);
        Assert.DoesNotContain(showAEp2.Name, cwNames);
        Assert.Contains(showBEp2.Name, cwNames);
        Assert.DoesNotContain(showBEp1.Name, cwNames);

        // Verify ContinueReading
        using var crRes = await adminClient.GetAsync($"HomeLayout/Query?kind=ContinueReading&limit=30&libraryId={libraryManager.RootFolder.Id:N}", ct);
        Assert.Equal(HttpStatusCode.OK, crRes.StatusCode);
        var crResult = await crRes.Content.ReadFromJsonAsync<QueryResult<BaseItemDto>>(_jsonOptions, ct);
        Assert.NotNull(crResult);
        var crNames = crResult!.Items.Select(i => i.Name).Where(n => n is not null && n.Contains(suffix, StringComparison.Ordinal)).ToList();
        Assert.Contains(bookA1.Name, crNames);
        Assert.Contains(bookB2.Name, crNames);
        Assert.DoesNotContain(bookB1.Name, crNames);

        // Verify ContinueListening
        using var clRes = await adminClient.GetAsync($"HomeLayout/Query?kind=ContinueListening&limit=30&libraryId={libraryManager.RootFolder.Id:N}", ct);
        Assert.Equal(HttpStatusCode.OK, clRes.StatusCode);
        var clResult = await clRes.Content.ReadFromJsonAsync<QueryResult<BaseItemDto>>(_jsonOptions, ct);
        Assert.NotNull(clResult);
        var clNames = clResult!.Items.Select(i => i.Name).Where(n => n is not null && n.Contains(suffix, StringComparison.Ordinal)).ToList();
        Assert.Contains(audioBookB.Name, clNames);
        Assert.Contains(trackA2.Name, clNames);
        Assert.DoesNotContain(trackA1.Name, clNames);
    }
}
