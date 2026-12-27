using System;
using System.IO;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using SkiaSharp;
using Xunit;

namespace Jellyfin.Drawing.Skia.Tests;

public sealed class SmartCollageBuilderTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SkiaEncoder _encoder;
    private readonly SmartCollageBuilder _builder;

    public SmartCollageBuilderTests()
    {
        _tempDir = Path.Join(Path.GetTempPath(), "jellyfin-collage-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);

        var appPaths = new FakeApplicationPaths(_tempDir);
        _encoder = new SkiaEncoder(NullLogger<SkiaEncoder>.Instance, appPaths);
        _builder = new SmartCollageBuilder(_encoder);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void BuildSmartCollageBitmap_ZeroItemsWithOverlayEnabled_ReturnsFallbackCardEvenWithNullTypeface()
    {
        using var bitmap = _builder.BuildSmartCollageBitmap(
            [],
            width: 400,
            height: 600,
            bordered: true,
            maxTileCount: 4,
            fallbackTitle: "My Empty Collection",
            enableFallbackOverlayText: true,
            explicitTypeface: null);

        Assert.NotNull(bitmap);
        Assert.Equal(400, bitmap!.Width);
        Assert.Equal(600, bitmap.Height);
    }

    [Fact]
    public void BuildSmartCollageBitmap_ZeroItemsWithOverlayDisabled_ReturnsNull()
    {
        using var bitmap = _builder.BuildSmartCollageBitmap(
            [],
            width: 400,
            height: 600,
            enableFallbackOverlayText: false);

        Assert.Null(bitmap);
    }

    [Fact]
    public void BuildSmartCollageBitmap_OneItem_RendersSingleCover()
    {
        var red = CreateTestImage("one.png", 600, 900, SKColors.Red);
        using var bitmap = _builder.BuildSmartCollageBitmap([red], width: 400, height: 600, bordered: true);

        Assert.NotNull(bitmap);
        Assert.Equal(400, bitmap!.Width);
        Assert.Equal(600, bitmap.Height);
        // Single cover fills edge-to-edge without inner border gap
        Assert.Equal(SKColors.Red, bitmap.GetPixel(0, 0));
        Assert.Equal(SKColors.Red, bitmap.GetPixel(200, 300));
    }

    [Fact]
    public void BuildSmartCollageBitmap_OneSmallItem_DoesNotUpscalePastSourceResolution()
    {
        var tiny = CreateTestImage("tiny.png", 100, 150, SKColors.Blue);
        using var bitmap = _builder.BuildSmartCollageBitmap([tiny], width: 400, height: 600, bordered: false);

        Assert.NotNull(bitmap);
        Assert.Equal(100, bitmap!.Width);
        Assert.Equal(150, bitmap.Height);
    }

    [Fact]
    public void BuildSmartCollageBitmap_TwoItemsPortrait_RendersTopAndBottomSplitWithBorder()
    {
        var red = CreateTestImage("p1.png", 600, 600, SKColors.Red);
        var green = CreateTestImage("p2.png", 600, 600, SKColors.Green);

        using var bitmap = _builder.BuildSmartCollageBitmap([red, green], width: 400, height: 600, bordered: true);

        Assert.NotNull(bitmap);
        Assert.Equal(SKColors.Red, bitmap!.GetPixel(200, 100));
        Assert.Equal(SKColors.Green, bitmap.GetPixel(200, 500));
        // Dark border gap in the middle
        Assert.Equal(new SKColor(0x14, 0x14, 0x14), bitmap.GetPixel(200, 299));
    }

    [Fact]
    public void BuildSmartCollageBitmap_ThreeItemsSquare_RendersHeroLeftAndTwoRight()
    {
        var red = CreateTestImage("s1.png", 600, 600, SKColors.Red);
        var green = CreateTestImage("s2.png", 600, 600, SKColors.Green);
        var blue = CreateTestImage("s3.png", 600, 600, SKColors.Blue);

        using var bitmap = _builder.BuildSmartCollageBitmap([red, green, blue], width: 600, height: 600, bordered: false);

        Assert.NotNull(bitmap);
        Assert.Equal(SKColors.Red, bitmap!.GetPixel(150, 300));
        Assert.Equal(SKColors.Green, bitmap.GetPixel(450, 150));
        Assert.Equal(SKColors.Blue, bitmap.GetPixel(450, 450));
    }

    [Fact]
    public void BuildSmartCollageBitmap_FiveItems_CapsAtFourAndRendersTwoByTwoGrid()
    {
        var paths = new[]
        {
            CreateTestImage("g1.png", 600, 600, SKColors.Red),
            CreateTestImage("g2.png", 600, 600, SKColors.Green),
            CreateTestImage("g3.png", 600, 600, SKColors.Blue),
            CreateTestImage("g4.png", 600, 600, SKColors.Yellow),
            CreateTestImage("g5.png", 600, 600, SKColors.Purple)
        };

        using var bitmap = _builder.BuildSmartCollageBitmap(paths, width: 600, height: 600, bordered: false, maxTileCount: 4);

        Assert.NotNull(bitmap);
        Assert.Equal(SKColors.Red, bitmap!.GetPixel(100, 100));
        Assert.Equal(SKColors.Green, bitmap.GetPixel(500, 100));
        Assert.Equal(SKColors.Blue, bitmap.GetPixel(100, 500));
        Assert.Equal(SKColors.Yellow, bitmap.GetPixel(500, 500));
    }

    [Fact]
    public void BuildSmartCollage_EncodedPng_PreservesRedAndBlueChannels()
    {
        var red = CreateTestImage("enc-red.png", 600, 600, SKColors.Red);
        var blue = CreateTestImage("enc-blue.png", 600, 600, SKColors.Blue);
        var outputPath = Path.Join(_tempDir, "encoded-collage.png");

        var created = _builder.BuildSmartCollage([red, blue], outputPath, width: 600, height: 600, bordered: false);
        Assert.True(created);

        using var decoded = SKBitmap.Decode(outputPath);
        Assert.NotNull(decoded);
        var leftPixel = decoded.GetPixel(150, 300);
        var rightPixel = decoded.GetPixel(450, 300);

        Assert.True(leftPixel.Red > 240 && leftPixel.Blue < 15, $"Expected red pixel, got {leftPixel}");
        Assert.True(rightPixel.Blue > 240 && rightPixel.Red < 15, $"Expected blue pixel, got {rightPixel}");
    }

    [Fact]
    public void BuildSmartCollageBitmap_MissingAndCorruptPaths_SkipsInvalidAndUsesValid()
    {
        var corrupt = Path.Join(_tempDir, "corrupt.png");
        File.WriteAllText(corrupt, "not a real png");
        var missing = Path.Join(_tempDir, "missing.png");
        var valid = CreateTestImage("valid.png", 600, 600, SKColors.Orange);

        using var bitmap = _builder.BuildSmartCollageBitmap([missing, corrupt, valid], width: 400, height: 400, bordered: false);

        Assert.NotNull(bitmap);
        Assert.Equal(SKColors.Orange, bitmap!.GetPixel(200, 200));
    }

    private string CreateTestImage(string fileName, int width, int height, SKColor color)
    {
        var path = Path.Join(_tempDir, fileName);
        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(color);
        using var stream = new SKFileWStream(path);
        using var pixmap = new SKPixmap(bitmap.Info, bitmap.GetPixels());
        Assert.True(pixmap.Encode(stream, SKEncodedImageFormat.Png, 100));
        return path;
    }

    private sealed class FakeApplicationPaths : IApplicationPaths
    {
        public FakeApplicationPaths(string root)
        {
            ProgramDataPath = root;
            WebPath = root;
            ProgramSystemPath = root;
            DataPath = root;
            VirtualDataPath = "%AppDataPath%";
            ImageCachePath = root;
            PluginsPath = root;
            PluginConfigurationsPath = root;
            LogDirectoryPath = root;
            ConfigurationDirectoryPath = root;
            SystemConfigurationFilePath = Path.Join(root, "system.xml");
            CachePath = root;
            TempDirectory = root;
            TrickplayPath = root;
            BackupPath = root;
        }

        public string ProgramDataPath { get; }

        public string WebPath { get; }

        public string ProgramSystemPath { get; }

        public string DataPath { get; }

        public string VirtualDataPath { get; }

        public string ImageCachePath { get; }

        public string PluginsPath { get; }

        public string PluginConfigurationsPath { get; }

        public string LogDirectoryPath { get; }

        public string ConfigurationDirectoryPath { get; }

        public string SystemConfigurationFilePath { get; }

        public string CachePath { get; set; }

        public string TempDirectory { get; }

        public string TrickplayPath { get; }

        public string BackupPath { get; }

        public void MakeSanityCheckOrThrow()
        {
        }

        public void CreateAndCheckMarker(string path, string markerName, bool recursive = false)
        {
        }
    }
}
