namespace MediaBrowser.Common.Configuration;

/// <summary>
/// Resolved directory layout for portable mode.
/// </summary>
/// <param name="BaseDirectory">The executable base directory.</param>
/// <param name="DataRoot">The <c>portable\</c> root directory (<c>ProgramDataPath</c>).</param>
/// <param name="ConfigDir">The configuration directory.</param>
/// <param name="CacheDir">The cache directory.</param>
/// <param name="LogDir">The log directory.</param>
/// <param name="TempDir">The temporary scratch directory.</param>
/// <param name="TranscodeDir">The default transcoding temp directory.</param>
/// <param name="WebDir">The web client directory.</param>
/// <param name="FFmpegDir">The local FFmpeg directory.</param>
public sealed record PortablePaths(
    string BaseDirectory,
    string DataRoot,
    string ConfigDir,
    string CacheDir,
    string LogDir,
    string TempDir,
    string TranscodeDir,
    string WebDir,
    string FFmpegDir);
