using System;
using System.Collections.Generic;
using System.IO;

namespace MediaBrowser.Common.Configuration;

/// <summary>
/// Tracks and resolves Windows portable-mode defaults relative to the server executable base directory.
/// </summary>
public static class PortableMode
{
    /// <summary>
    /// Environment variable that enables portable mode when set to a truthy value.
    /// </summary>
    public const string EnvironmentVariableName = "JELLYFIN_PORTABLE";

    /// <summary>
    /// Subfolder next to the executable containing all generated portable server state.
    /// </summary>
    public const string PortableDataFolderName = "portable";

    /// <summary>
    /// Subfolder next to the executable where bundled FFmpeg binaries are discovered.
    /// </summary>
    public const string FFmpegFolderName = "ffmpeg";

    /// <summary>
    /// Marker file names next to the executable that automatically enable portable mode.
    /// </summary>
    public static readonly IReadOnlyList<string> MarkerFileNames = ["portable.txt", ".portable"];

    private const string ActiveKey = "Jellyfin.Portable.IsActive";
    private const string BaseDirKey = "Jellyfin.Portable.BaseDirectory";
    private const string DataRootKey = "Jellyfin.Portable.DataRoot";
    private const string TempDirKey = "Jellyfin.Portable.TempDirectory";
    private const string TranscodeDirKey = "Jellyfin.Portable.TranscodeDirectory";

    /// <summary>
    /// Gets a value indicating whether portable mode is currently active for this process.
    /// </summary>
    public static bool IsActive => AppContext.GetData(ActiveKey) is true;

    /// <summary>
    /// Gets the resolved executable base directory when portable mode is active.
    /// </summary>
    public static string? BaseDirectory => AppContext.GetData(BaseDirKey) as string;

    /// <summary>
    /// Gets the portable data root directory (<c>&lt;base&gt;\portable</c>) when portable mode is active.
    /// </summary>
    public static string? DataRoot => AppContext.GetData(DataRootKey) as string;

    /// <summary>
    /// Gets the portable temporary directory (<c>&lt;base&gt;\portable\temp</c>) when portable mode is active.
    /// </summary>
    public static string? TempDirectory => AppContext.GetData(TempDirKey) as string;

    /// <summary>
    /// Gets the default portable transcoding directory (<c>&lt;base&gt;\portable\transcodes</c>) when portable mode is active.
    /// </summary>
    public static string? TranscodeDirectory => AppContext.GetData(TranscodeDirKey) as string;

    /// <summary>
    /// Determines whether portable mode should be activated based on CLI flag, environment variable, or marker file.
    /// </summary>
    /// <param name="portableFlag">Whether the <c>--portable</c> command-line flag was specified.</param>
    /// <param name="baseDirectory">The directory containing the server executable.</param>
    /// <param name="envValue">Optional explicit value for <see cref="EnvironmentVariableName"/> (defaults to reading the process environment).</param>
    /// <returns><c>true</c> if portable mode should be active; otherwise, <c>false</c>.</returns>
    public static bool ShouldEnable(bool portableFlag, string baseDirectory, string? envValue = null)
    {
        if (portableFlag)
        {
            return true;
        }

        var rawEnv = envValue ?? Environment.GetEnvironmentVariable(EnvironmentVariableName);
        if (IsTruthy(rawEnv))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(baseDirectory))
        {
            return false;
        }

        foreach (var marker in MarkerFileNames)
        {
            if (File.Exists(Path.Join(baseDirectory, marker)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Activates portable mode for the current process using the given executable base directory.
    /// </summary>
    /// <param name="baseDirectory">The base directory containing the server executable.</param>
    /// <returns>The resolved portable directory layout.</returns>
    public static PortablePaths Configure(string baseDirectory)
    {
        var fullBase = Path.GetFullPath(baseDirectory);
        var paths = ComputePaths(fullBase);

        AppContext.SetData(ActiveKey, true);
        AppContext.SetData(BaseDirKey, paths.BaseDirectory);
        AppContext.SetData(DataRootKey, paths.DataRoot);
        AppContext.SetData(TempDirKey, paths.TempDir);
        AppContext.SetData(TranscodeDirKey, paths.TranscodeDir);

        return paths;
    }

    /// <summary>
    /// Resets portable mode state for the current process (intended for unit tests).
    /// </summary>
    public static void Reset()
    {
        AppContext.SetData(ActiveKey, false);
        AppContext.SetData(BaseDirKey, null);
        AppContext.SetData(DataRootKey, null);
        AppContext.SetData(TempDirKey, null);
        AppContext.SetData(TranscodeDirKey, null);
    }

    /// <summary>
    /// Computes the portable directory layout for a given base directory without modifying global state.
    /// </summary>
    /// <param name="baseDirectory">The base directory containing the server executable.</param>
    /// <returns>A <see cref="PortablePaths"/> instance containing all relative subdirectories.</returns>
    public static PortablePaths ComputePaths(string baseDirectory)
    {
        var fullBase = Path.GetFullPath(baseDirectory);
        var dataRoot = Path.Join(fullBase, PortableDataFolderName);
        return new PortablePaths(
            BaseDirectory: fullBase,
            DataRoot: dataRoot,
            ConfigDir: Path.Join(dataRoot, "config"),
            CacheDir: Path.Join(dataRoot, "cache"),
            LogDir: Path.Join(dataRoot, "log"),
            TempDir: Path.Join(dataRoot, "temp"),
            TranscodeDir: Path.Join(dataRoot, "transcodes"),
            WebDir: Path.Join(fullBase, "jellyfin-web"),
            FFmpegDir: Path.Join(fullBase, FFmpegFolderName));
    }

    /// <summary>
    /// Looks for a bundled FFmpeg executable under <c>&lt;base&gt;\ffmpeg\</c> or <c>&lt;base&gt;\ffmpeg\bin\</c>.
    /// </summary>
    /// <param name="baseDirectory">The base directory containing the server executable.</param>
    /// <returns>The full path to the local FFmpeg executable if found; otherwise, <c>null</c>.</returns>
    public static string? FindLocalFFmpegPath(string? baseDirectory = null)
    {
        var root = baseDirectory ?? BaseDirectory;
        if (string.IsNullOrWhiteSpace(root))
        {
            return null;
        }

        string[] executableNames = OperatingSystem.IsWindows()
            ? ["ffmpeg.exe"]
            : ["ffmpeg", "ffmpeg.exe"];

        string[] candidateDirs =
        [
            Path.Join(root, FFmpegFolderName),
            Path.Join(root, FFmpegFolderName, "bin")
        ];

        foreach (var dir in candidateDirs)
        {
            foreach (var exe in executableNames)
            {
                var candidate = Path.Join(dir, exe);
                if (File.Exists(candidate))
                {
                    return Path.GetFullPath(candidate);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Replaces the concrete <see cref="IApplicationPaths.DataPath"/> prefix in a file path with <see cref="IApplicationPaths.VirtualDataPath"/>.
    /// </summary>
    /// <param name="path">The path to normalize.</param>
    /// <param name="appPaths">The application paths instance.</param>
    /// <returns>The tokenized path if it matched; otherwise, the original path.</returns>
    public static string ReverseDataPath(string path, IApplicationPaths appPaths)
    {
        if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(appPaths?.DataPath) || string.IsNullOrEmpty(appPaths.VirtualDataPath))
        {
            return path;
        }

        return path.Replace(appPaths.DataPath, appPaths.VirtualDataPath, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Expands <see cref="IApplicationPaths.VirtualDataPath"/> back to the concrete <see cref="IApplicationPaths.DataPath"/>.
    /// </summary>
    /// <param name="path">The path to expand.</param>
    /// <param name="appPaths">The application paths instance.</param>
    /// <returns>The expanded path.</returns>
    public static string ExpandDataPath(string path, IApplicationPaths appPaths)
    {
        if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(appPaths?.DataPath) || string.IsNullOrEmpty(appPaths.VirtualDataPath))
        {
            return path;
        }

        return path.Replace(appPaths.VirtualDataPath, appPaths.DataPath, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsTruthy(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return value.Equals("true", StringComparison.OrdinalIgnoreCase)
            || value.Equals("1", StringComparison.Ordinal)
            || value.Equals("yes", StringComparison.OrdinalIgnoreCase);
    }
}
