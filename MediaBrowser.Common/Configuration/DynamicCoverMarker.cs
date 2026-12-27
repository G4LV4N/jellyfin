using System;
using System.IO;

namespace MediaBrowser.Common.Configuration;

/// <summary>
/// Zero-migration sidecar markers stored inside an item's internal metadata folder to distinguish
/// manually uploaded/locked primary images from auto-generated dynamic covers and track content signatures.
/// </summary>
public static class DynamicCoverMarker
{
    /// <summary>
    /// Sidecar marker indicating the primary image was manually uploaded or downloaded by a user.
    /// </summary>
    public const string CustomPrimaryFileName = ".custom-primary";

    /// <summary>
    /// Sidecar file storing the last generated dynamic cover signature.
    /// </summary>
    public const string StateFileName = ".dynamic-cover-state";

    /// <summary>
    /// Returns <c>true</c> if the item has a custom primary image marker.
    /// </summary>
    /// <param name="internalMetadataPath">The item's internal metadata directory path.</param>
    /// <returns><c>true</c> when marked custom; otherwise, <c>false</c>.</returns>
    public static bool HasCustomPrimaryMarker(string? internalMetadataPath)
    {
        if (string.IsNullOrWhiteSpace(internalMetadataPath))
        {
            return false;
        }

        return File.Exists(Path.Join(internalMetadataPath, CustomPrimaryFileName));
    }

    /// <summary>
    /// Writes the custom primary image marker for the specified item.
    /// </summary>
    /// <param name="internalMetadataPath">The item's internal metadata directory path.</param>
    public static void WriteCustomPrimaryMarker(string? internalMetadataPath)
    {
        if (string.IsNullOrWhiteSpace(internalMetadataPath))
        {
            return;
        }

        Directory.CreateDirectory(internalMetadataPath);
        File.WriteAllText(
            Path.Join(internalMetadataPath, CustomPrimaryFileName),
            DateTimeOffset.UtcNow.ToString("O"));
    }

    /// <summary>
    /// Removes the custom primary image marker if present.
    /// </summary>
    /// <param name="internalMetadataPath">The item's internal metadata directory path.</param>
    public static void RemoveCustomPrimaryMarker(string? internalMetadataPath)
    {
        if (string.IsNullOrWhiteSpace(internalMetadataPath))
        {
            return;
        }

        var markerPath = Path.Join(internalMetadataPath, CustomPrimaryFileName);
        if (File.Exists(markerPath))
        {
            File.Delete(markerPath);
        }
    }

    /// <summary>
    /// Reads the last saved dynamic cover state signature for an item.
    /// </summary>
    /// <param name="internalMetadataPath">The item's internal metadata directory path.</param>
    /// <returns>The stored signature string, or <c>null</c> if none exists.</returns>
    public static string? ReadState(string? internalMetadataPath)
    {
        if (string.IsNullOrWhiteSpace(internalMetadataPath))
        {
            return null;
        }

        var statePath = Path.Join(internalMetadataPath, StateFileName);
        return File.Exists(statePath) ? File.ReadAllText(statePath).Trim() : null;
    }

    /// <summary>
    /// Writes the current dynamic cover state signature for an item.
    /// </summary>
    /// <param name="internalMetadataPath">The item's internal metadata directory path.</param>
    /// <param name="signature">The signature representing the source items and style options.</param>
    public static void WriteState(string? internalMetadataPath, string signature)
    {
        if (string.IsNullOrWhiteSpace(internalMetadataPath))
        {
            return;
        }

        Directory.CreateDirectory(internalMetadataPath);
        File.WriteAllText(Path.Join(internalMetadataPath, StateFileName), signature);
    }

    /// <summary>
    /// Removes the saved dynamic cover state signature if present.
    /// </summary>
    /// <param name="internalMetadataPath">The item's internal metadata directory path.</param>
    public static void RemoveState(string? internalMetadataPath)
    {
        if (string.IsNullOrWhiteSpace(internalMetadataPath))
        {
            return;
        }

        var statePath = Path.Join(internalMetadataPath, StateFileName);
        if (File.Exists(statePath))
        {
            File.Delete(statePath);
        }
    }
}
