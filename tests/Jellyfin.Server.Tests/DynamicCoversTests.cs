using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.Collections;
using Emby.Server.Implementations.Images;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Drawing;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.IO;
using Moq;
using Xunit;

namespace Jellyfin.Server.Tests;

public sealed class DynamicCoversTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _internalMetaDir;

    public DynamicCoversTests()
    {
        _tempDir = Path.Join(Path.GetTempPath(), "jellyfin-dynamic-covers-tests-" + Guid.NewGuid().ToString("N"));
        _internalMetaDir = Path.Join(_tempDir, "metadata", "library", "ab", "abcdef");
        Directory.CreateDirectory(_internalMetaDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void IsProtectedPrimaryImage_ProtectsCustomMarkerEvenInsideInternalMetadataPath()
    {
        var fs = new Mock<IFileSystem>();
        var internalImagePath = Path.Join(_internalMetaDir, "poster.png");
        fs.Setup(x => x.ContainsSubPath(_internalMetaDir, internalImagePath)).Returns(true);

        var item = new TestBoxSet(_internalMetaDir);
        var image = new ItemImageInfo { Path = internalImagePath, Type = ImageType.Primary };

        Assert.False(DynamicCoverHelper.IsProtectedPrimaryImage(item, image, fs.Object));

        DynamicCoverMarker.WriteCustomPrimaryMarker(_internalMetaDir);
        Assert.True(DynamicCoverHelper.IsProtectedPrimaryImage(item, image, fs.Object));

        DynamicCoverMarker.RemoveCustomPrimaryMarker(_internalMetaDir);
        Assert.False(DynamicCoverHelper.IsProtectedPrimaryImage(item, image, fs.Object));
    }

    [Fact]
    public void IsProtectedPrimaryImage_ProtectsExternalRemoteAndMarkedButAllowsMetadataLockedAutoCover()
    {
        var fs = new Mock<IFileSystem>();
        var internalImagePath = Path.Join(_internalMetaDir, "poster.png");
        var externalImagePath = Path.Join(_tempDir, "custom", "poster.png");
        fs.Setup(x => x.ContainsSubPath(_internalMetaDir, internalImagePath)).Returns(true);
        fs.Setup(x => x.ContainsSubPath(_internalMetaDir, externalImagePath)).Returns(false);

        // UI-created BoxSets default to IsLocked = true (metadata lock); auto-generated covers inside InternalMetadataPath must still update
        var metadataLockedItem = new TestBoxSet(_internalMetaDir) { IsLocked = true };
        Assert.False(DynamicCoverHelper.IsProtectedPrimaryImage(metadataLockedItem, new ItemImageInfo { Path = internalImagePath, Type = ImageType.Primary }, fs.Object));

        // External and remote images are always protected
        var unlockedItem = new TestBoxSet(_internalMetaDir);
        Assert.True(DynamicCoverHelper.IsProtectedPrimaryImage(unlockedItem, new ItemImageInfo { Path = externalImagePath, Type = ImageType.Primary }, fs.Object));
        Assert.True(DynamicCoverHelper.IsProtectedPrimaryImage(unlockedItem, new ItemImageInfo { Path = "https://example.com/poster.jpg", Type = ImageType.Primary }, fs.Object));
    }

    [Fact]
    public void CollectionImageProvider_ImplementsPreRefreshProviderForLockedCollections()
    {
        Assert.True(typeof(IPreRefreshProvider).IsAssignableFrom(typeof(CollectionImageProvider)));
        Assert.True(typeof(IPreRefreshProvider).IsAssignableFrom(typeof(PlaylistImageProvider)));
    }

    [Fact]
    public void ShouldUseSquareFraming_AutoDetectsMoviesBooksAndAudioOrMixed()
    {
        var options = new DynamicCoverOptions { FramingMode = DynamicCoverFramingMode.Auto };
        var boxSet = new BoxSet();
        var playlist = new MediaBrowser.Controller.Playlists.Playlist();

        Assert.False(DynamicCoverHelper.ShouldUseSquareFraming(boxSet, [new Movie(), new Book()], options));
        Assert.False(DynamicCoverHelper.ShouldUseSquareFraming(playlist, [new Movie(), new Book()], options));
        Assert.True(DynamicCoverHelper.ShouldUseSquareFraming(playlist, [new Audio()], options));
        Assert.True(DynamicCoverHelper.ShouldUseSquareFraming(playlist, [new Movie(), new Audio()], options));
        Assert.True(DynamicCoverHelper.ShouldUseSquareFraming(playlist, [], options));
        Assert.False(DynamicCoverHelper.ShouldUseSquareFraming(boxSet, [], options));
    }

    [Fact]
    public async Task CollectionImageProvider_GeneratesCoverForUnlockedBoxSet()
    {
        var fs = new Mock<IFileSystem>();
        var providerManager = new Mock<IProviderManager>();
        var appPaths = new Mock<IApplicationPaths>();
        appPaths.SetupGet(x => x.TempDirectory).Returns(_tempDir);
        var imageProcessor = new Mock<IImageProcessor>();
        imageProcessor.SetupGet(x => x.SupportsImageCollageCreation).Returns(true);
        imageProcessor
            .Setup(x => x.CreateImageCollage(It.IsAny<ImageCollageOptions>(), It.IsAny<string?>()))
            .Callback<ImageCollageOptions, string?>((opts, _) => File.WriteAllText(opts.OutputPath, "fake-png"));

        var provider = new CollectionImageProvider(fs.Object, providerManager.Object, appPaths.Object, imageProcessor.Object);
        var boxSet = new TestBoxSet(_internalMetaDir) { Name = "My Sci-Fi Collection", IsLocked = false };

        var result = await provider.FetchAsync(boxSet, new MetadataRefreshOptions(new DirectoryService(fs.Object)), CancellationToken.None);

        Assert.True(result.HasFlag(ItemUpdateType.ImageUpdate));
        providerManager.Verify(
            x => x.SaveImage(boxSet, It.IsAny<string>(), It.IsAny<string>(), ImageType.Primary, null, false, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task CollectionImageProvider_SkipsCustomMarkedImageInsideInternalMetadataPath()
    {
        var fs = new Mock<IFileSystem>();
        var internalImagePath = Path.Join(_internalMetaDir, "poster.png");
        fs.Setup(x => x.ContainsSubPath(_internalMetaDir, internalImagePath)).Returns(true);
        var providerManager = new Mock<IProviderManager>();
        var appPaths = new Mock<IApplicationPaths>();
        appPaths.SetupGet(x => x.TempDirectory).Returns(_tempDir);
        var imageProcessor = new Mock<IImageProcessor>();
        imageProcessor.SetupGet(x => x.SupportsImageCollageCreation).Returns(true);

        DynamicCoverMarker.WriteCustomPrimaryMarker(_internalMetaDir);

        var provider = new CollectionImageProvider(fs.Object, providerManager.Object, appPaths.Object, imageProcessor.Object);
        var boxSet = new TestBoxSet(_internalMetaDir)
        {
            Name = "Custom Locked Collection",
            IsLocked = false,
            ImageInfos = [new ItemImageInfo { Path = internalImagePath, Type = ImageType.Primary }]
        };

        var result = await provider.FetchAsync(boxSet, new MetadataRefreshOptions(new DirectoryService(fs.Object)), CancellationToken.None);

        Assert.Equal(ItemUpdateType.None, result);
        providerManager.Verify(
            x => x.SaveImage(It.IsAny<BaseItem>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<ImageType>(), It.IsAny<int?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task DynamicCoverRefreshService_DebouncesBulkUpdatesIntoSingleRefresh()
    {
        var count = 0;
        var tcs = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new DynamicCoverRefreshService(id =>
        {
            Interlocked.Increment(ref count);
            tcs.TrySetResult(id);
        });

        var itemId = Guid.NewGuid();
        var ct = TestContext.Current.CancellationToken;
        for (var i = 0; i < 10; i++)
        {
            service.Schedule(itemId, TimeSpan.FromMilliseconds(80));
            await Task.Delay(10, ct);
        }

        var completed = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        await Task.Delay(120, ct);

        Assert.Equal(itemId, completed);
        Assert.Equal(1, count);
    }

    private sealed class TestBoxSet : BoxSet
    {
        private readonly string _internalMetadataPath;

        public TestBoxSet(string internalMetadataPath)
        {
            _internalMetadataPath = internalMetadataPath;
        }

        public override string GetInternalMetadataPath() => _internalMetadataPath;
    }
}
