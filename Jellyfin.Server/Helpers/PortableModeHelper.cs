using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Linq;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Server.Helpers;

/// <summary>
/// Startup helpers specific to Windows portable mode.
/// </summary>
public static class PortableModeHelper
{
    /// <summary>
    /// Directs process-local temporary directory environment variables into the portable temp folder.
    /// Existing user-configured <c>SQLITE_TMPDIR</c> values are preserved.
    /// </summary>
    /// <param name="tempDirectory">The portable temp directory path.</param>
    public static void ApplyTempEnvironment(string tempDirectory)
    {
        Directory.CreateDirectory(tempDirectory);

        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SQLITE_TMPDIR")))
        {
            Environment.SetEnvironmentVariable("SQLITE_TMPDIR", tempDirectory);
        }

        Environment.SetEnvironmentVariable("TEMP", tempDirectory);
        Environment.SetEnvironmentVariable("TMP", tempDirectory);
    }

    /// <summary>
    /// Warns if <c>encoding.xml</c> contains stale absolute paths that no longer exist after moving the portable folder.
    /// Does not modify or delete user configuration destructively.
    /// </summary>
    /// <param name="configurationManager">The configuration manager.</param>
    /// <param name="logger">The logger.</param>
    public static void WarnOnStaleEncodingPaths(IConfigurationManager configurationManager, ILogger logger)
    {
        if (!PortableMode.IsActive)
        {
            return;
        }

        var encodingOptions = configurationManager.GetEncodingOptions();
        if (!string.IsNullOrWhiteSpace(encodingOptions.TranscodingTempPath)
            && Path.IsPathRooted(encodingOptions.TranscodingTempPath)
            && !Directory.Exists(encodingOptions.TranscodingTempPath))
        {
            logger.LogWarning(
                "Portable mode: configured TranscodingTempPath '{ConfiguredPath}' does not exist (the portable folder or drive letter may have moved). Falling back to '{FallbackPath}'.",
                encodingOptions.TranscodingTempPath,
                PortableMode.TranscodeDirectory);
        }

        if (!string.IsNullOrWhiteSpace(encodingOptions.EncoderAppPath)
            && Path.IsPathRooted(encodingOptions.EncoderAppPath)
            && !File.Exists(encodingOptions.EncoderAppPath))
        {
            logger.LogWarning(
                "Portable mode: configured EncoderAppPath '{ConfiguredPath}' does not exist (the portable folder or drive letter may have moved). Falling back to portable FFmpeg discovery.",
                encodingOptions.EncoderAppPath);
        }
    }

    /// <summary>
    /// Scans configured library shortcut files (<c>.mblink</c> and <c>options.xml</c>) and logs clear warnings
    /// for any missing absolute media library paths without deleting or modifying library entries.
    /// </summary>
    /// <param name="appPaths">The server application paths.</param>
    /// <param name="logger">The logger.</param>
    /// <returns>The list of missing absolute media paths detected.</returns>
    public static IReadOnlyList<string> CheckMediaLibraryPaths(IServerApplicationPaths appPaths, ILogger logger)
    {
        var missingPaths = new List<string>();
        var defaultViewsPath = appPaths.DefaultUserViewsPath;
        if (!Directory.Exists(defaultViewsPath))
        {
            return missingPaths;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var libraryDir in Directory.EnumerateDirectories(defaultViewsPath))
        {
            var libraryName = Path.GetFileName(libraryDir);
            foreach (var rawPath in EnumerateConfiguredLibraryPaths(libraryDir))
            {
                var expanded = rawPath
                    .Replace(appPaths.VirtualDataPath, appPaths.DataPath, StringComparison.OrdinalIgnoreCase)
                    .Replace(appPaths.VirtualInternalMetadataPath, appPaths.InternalMetadataPath, StringComparison.OrdinalIgnoreCase)
                    .Trim();

                if (string.IsNullOrWhiteSpace(expanded) || !seen.Add(expanded))
                {
                    continue;
                }

                if (Path.IsPathRooted(expanded) && !Directory.Exists(expanded))
                {
                    missingPaths.Add(expanded);
                    logger.LogWarning(
                        "Portable mode: media library '{LibraryName}' references missing path '{MediaPath}'. If you moved the portable folder or drive letter, update the library path in the dashboard (nothing has been deleted from the database).",
                        libraryName,
                        expanded);
                }
            }
        }

        return missingPaths;
    }

    private static IEnumerable<string> EnumerateConfiguredLibraryPaths(string libraryDir)
    {
        foreach (var mblinkFile in Directory.EnumerateFiles(libraryDir, "*.mblink"))
        {
            string? content = null;
            try
            {
                content = File.ReadAllText(mblinkFile);
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(content))
            {
                yield return content.Trim();
            }
        }

        var optionsPath = Path.Join(libraryDir, "options.xml");
        if (!File.Exists(optionsPath))
        {
            yield break;
        }

        XDocument doc;
        try
        {
            doc = XDocument.Load(optionsPath);
        }
        catch (Exception)
        {
            yield break;
        }

        foreach (var pathElement in doc.Descendants("MediaPathInfo").Elements("Path"))
        {
            if (!string.IsNullOrWhiteSpace(pathElement.Value))
            {
                yield return pathElement.Value.Trim();
            }
        }
    }
}
