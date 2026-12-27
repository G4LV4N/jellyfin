using System;
using System.IO;
using Emby.Server.Implementations;
using Jellyfin.Server;
using Jellyfin.Server.Helpers;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Server.Tests;

public sealed class PortableModeTests : IDisposable
{
    private readonly string _tempRoot;

    public PortableModeTests()
    {
        PortableMode.Reset();
        _tempRoot = Path.Join(Path.GetTempPath(), "jellyfin-portable-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        PortableMode.Reset();
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    [Fact]
    public void ShouldEnable_DetectsMarkerFileFlagAndEnvVar()
    {
        Assert.False(PortableMode.ShouldEnable(false, _tempRoot, envValue: string.Empty));
        Assert.True(PortableMode.ShouldEnable(true, _tempRoot, envValue: string.Empty));
        Assert.True(PortableMode.ShouldEnable(false, _tempRoot, envValue: "true"));
        Assert.True(PortableMode.ShouldEnable(false, _tempRoot, envValue: "1"));

        var markerPath = Path.Join(_tempRoot, "portable.txt");
        File.WriteAllText(markerPath, string.Empty);
        Assert.True(PortableMode.ShouldEnable(false, _tempRoot, envValue: string.Empty));
    }

    [Fact]
    public void CreateApplicationPaths_PortableModeUsesSubdirectoriesUnderBaseDirectory()
    {
        var originalTemp = Environment.GetEnvironmentVariable("TEMP");
        var originalTmp = Environment.GetEnvironmentVariable("TMP");
        var originalSqliteTmp = Environment.GetEnvironmentVariable("SQLITE_TMPDIR");

        try
        {
            Environment.SetEnvironmentVariable("SQLITE_TMPDIR", null);
            var options = new StartupOptions { Portable = true };

            var appPaths = StartupHelpers.CreateApplicationPaths(options, _tempRoot);
            var expectedPortable = Path.Join(_tempRoot, "portable");

            Assert.True(PortableMode.IsActive);
            Assert.Equal(expectedPortable, appPaths.ProgramDataPath);
            Assert.Equal(Path.Join(expectedPortable, "data"), appPaths.DataPath);
            Assert.Equal(Path.Join(expectedPortable, "config"), appPaths.ConfigurationDirectoryPath);
            Assert.Equal(Path.Join(expectedPortable, "cache"), appPaths.CachePath);
            Assert.Equal(Path.Join(expectedPortable, "log"), appPaths.LogDirectoryPath);
            Assert.Equal(Path.Join(expectedPortable, "temp"), appPaths.TempDirectory);
            Assert.Equal(Path.Join(_tempRoot, "jellyfin-web"), appPaths.WebPath);
            Assert.Equal(Path.Join(expectedPortable, "transcodes"), PortableMode.TranscodeDirectory);
            Assert.Equal(Path.Join(expectedPortable, "temp"), Environment.GetEnvironmentVariable("SQLITE_TMPDIR"));
            Assert.True(Directory.Exists(appPaths.TempDirectory));
            Assert.True(Directory.Exists(PortableMode.TranscodeDirectory));
        }
        finally
        {
            Environment.SetEnvironmentVariable("TEMP", originalTemp);
            Environment.SetEnvironmentVariable("TMP", originalTmp);
            Environment.SetEnvironmentVariable("SQLITE_TMPDIR", originalSqliteTmp);
        }
    }

    [Fact]
    public void CreateApplicationPaths_ExplicitCliFlagsOverridePortableDefaults()
    {
        var originalTemp = Environment.GetEnvironmentVariable("TEMP");
        var originalTmp = Environment.GetEnvironmentVariable("TMP");
        var originalSqliteTmp = Environment.GetEnvironmentVariable("SQLITE_TMPDIR");

        try
        {
            var customData = Path.Join(_tempRoot, "custom-data");
            var customConfig = Path.Join(_tempRoot, "custom-config");
            var customWeb = Path.Join(_tempRoot, "custom-web");
            var options = new StartupOptions
            {
                Portable = true,
                DataDir = customData,
                ConfigDir = customConfig,
                WebDir = customWeb
            };

            var appPaths = StartupHelpers.CreateApplicationPaths(options, _tempRoot);

            Assert.Equal(customData, appPaths.ProgramDataPath);
            Assert.Equal(customConfig, appPaths.ConfigurationDirectoryPath);
            Assert.Equal(customWeb, appPaths.WebPath);
            Assert.Equal(Path.Join(customData, "cache"), appPaths.CachePath);
            Assert.Equal(Path.Join(customData, "log"), appPaths.LogDirectoryPath);
        }
        finally
        {
            Environment.SetEnvironmentVariable("TEMP", originalTemp);
            Environment.SetEnvironmentVariable("TMP", originalTmp);
            Environment.SetEnvironmentVariable("SQLITE_TMPDIR", originalSqliteTmp);
        }
    }

    [Fact]
    public void FindLocalFFmpegPath_ChecksFfmpegAndBinSubfolder()
    {
        Assert.Null(PortableMode.FindLocalFFmpegPath(_tempRoot));

        var binDir = Path.Join(_tempRoot, "ffmpeg", "bin");
        Directory.CreateDirectory(binDir);
        var binExe = Path.Join(binDir, "ffmpeg.exe");
        File.WriteAllText(binExe, string.Empty);
        Assert.Equal(Path.GetFullPath(binExe), PortableMode.FindLocalFFmpegPath(_tempRoot));

        var directExe = Path.Join(_tempRoot, "ffmpeg", "ffmpeg.exe");
        File.WriteAllText(directExe, string.Empty);
        Assert.Equal(Path.GetFullPath(directExe), PortableMode.FindLocalFFmpegPath(_tempRoot));
    }

    [Fact]
    public void CheckMediaLibraryPaths_ReportsMissingAbsolutePathsWithoutDeleting()
    {
        var paths = PortableMode.ComputePaths(_tempRoot);
        var appPaths = new ServerApplicationPaths(paths.DataRoot, paths.LogDir, paths.ConfigDir, paths.CacheDir, paths.WebDir, paths.TempDir);
        var libraryDir = Path.Join(appPaths.DefaultUserViewsPath, "Movies");
        Directory.CreateDirectory(libraryDir);
        var missingMediaDir = Path.Join(_tempRoot, "does-not-exist-movies");
        var mblinkFile = Path.Join(libraryDir, "Movies.mblink");
        File.WriteAllText(mblinkFile, missingMediaDir);

        var missing = PortableModeHelper.CheckMediaLibraryPaths(appPaths, NullLogger.Instance);

        Assert.Single(missing);
        Assert.Equal(missingMediaDir, missing[0]);
        Assert.True(File.Exists(mblinkFile));
    }

    [Fact]
    public void ReverseAndExpandDataPath_RoundTripsPortablePaths()
    {
        var paths = PortableMode.ComputePaths(_tempRoot);
        var appPaths = new ServerApplicationPaths(paths.DataRoot, paths.LogDir, paths.ConfigDir, paths.CacheDir, paths.WebDir, paths.TempDir);
        var concretePath = Path.Join(appPaths.DataPath, "users", "avatar.png");

        var reversed = PortableMode.ReverseDataPath(concretePath, appPaths);
        Assert.StartsWith(appPaths.VirtualDataPath, reversed, StringComparison.Ordinal);

        var expanded = PortableMode.ExpandDataPath(reversed, appPaths);
        Assert.Equal(concretePath, expanded);
    }
}
