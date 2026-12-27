using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.IO;

namespace Emby.Server.Implementations.Images;

/// <summary>
/// Shared helpers for Emby-style dynamic cover framing, custom-image protection, and state signatures.
/// </summary>
public static class DynamicCoverHelper
{
    /// <summary>
    /// Standard portrait poster cover width (2:3 ratio).
    /// </summary>
    public const int PortraitWidth = 400;

    /// <summary>
    /// Standard portrait poster cover height (2:3 ratio).
    /// </summary>
    public const int PortraitHeight = 600;

    /// <summary>
    /// Standard square cover width (1:1 ratio).
    /// </summary>
    public const int SquareWidth = 600;

    /// <summary>
    /// Standard square cover height (1:1 ratio).
    /// </summary>
    public const int SquareHeight = 600;

    /// <summary>
    /// Determines whether a primary image must be protected from being overwritten by dynamic cover generation.
    /// </summary>
    /// <param name="item">The collection or playlist item.</param>
    /// <param name="image">The current primary image info, if any.</param>
    /// <param name="fileSystem">The filesystem helper.</param>
    /// <returns><c>true</c> if the primary image is custom, remote, external, or locked; otherwise, <c>false</c>.</returns>
    public static bool IsProtectedPrimaryImage(BaseItem item, ItemImageInfo? image, IFileSystem fileSystem)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(fileSystem);

        var internalMetadataPath = item.GetInternalMetadataPath();
        if (DynamicCoverMarker.HasCustomPrimaryMarker(internalMetadataPath))
        {
            return true;
        }

        if (image is null)
        {
            return false;
        }

        if (!image.IsLocalFile)
        {
            return true;
        }

        if (!fileSystem.ContainsSubPath(internalMetadataPath, image.Path))
        {
            return true;
        }

        // Do not treat BoxSet/Playlist IsLocked (metadata lock, enabled by default for UI-created collections)
        // as a custom image lock — custom/uploaded/downloaded primary images are protected by .custom-primary,
        // remote URLs, or being stored outside InternalMetadataPath.
        return false;
    }

    /// <summary>
    /// Determines whether to render a square (600x600) or portrait (400x600) cover for a collection or playlist.
    /// Portrait is used for Movies, Shows, Books, Comics, and BoxSets; square is used for audio-only or mixed playlists.
    /// </summary>
    /// <param name="primaryItem">The collection or playlist item.</param>
    /// <param name="items">Resolved child items with artwork.</param>
    /// <param name="options">Current dynamic cover options.</param>
    /// <returns><c>true</c> for square framing; <c>false</c> for portrait poster framing.</returns>
    public static bool ShouldUseSquareFraming(BaseItem primaryItem, IReadOnlyList<BaseItem> items, DynamicCoverOptions options)
    {
        ArgumentNullException.ThrowIfNull(primaryItem);
        ArgumentNullException.ThrowIfNull(options);

        if (options.FramingMode == DynamicCoverFramingMode.Square)
        {
            return true;
        }

        if (options.FramingMode == DynamicCoverFramingMode.Portrait)
        {
            return false;
        }

        if (items is null || items.Count == 0)
        {
            return primaryItem is not BoxSet;
        }

        var hasAudio = false;
        var hasPortraitVisual = false;

        foreach (var child in items)
        {
            if (child is Audio || child is MusicAlbum || child is MusicArtist || child is AudioBook)
            {
                hasAudio = true;
            }
            else if (child is Movie || child is Series || child is Episode || child is Video || child is Book || child is BoxSet)
            {
                hasPortraitVisual = true;
            }
            else
            {
                // Mixed/unknown item types (e.g., Photos) default to square framing in playlists
                if (primaryItem is not BoxSet)
                {
                    return true;
                }
            }
        }

        if (hasAudio && hasPortraitVisual)
        {
            return true;
        }

        if (hasAudio)
        {
            return true;
        }

        return !hasPortraitVisual && primaryItem is not BoxSet;
    }

    /// <summary>
    /// Computes a stable SHA-256 signature representing the inputs and style settings for a generated cover.
    /// </summary>
    /// <param name="inputPaths">Ordered artwork paths selected for the collage.</param>
    /// <param name="width">Target canvas width.</param>
    /// <param name="height">Target canvas height.</param>
    /// <param name="options">Dynamic cover configuration options.</param>
    /// <param name="fallbackTitle">Fallback overlay title (only included when 0 inputs exist).</param>
    /// <param name="fileSystem">Filesystem used to read source modification times.</param>
    /// <returns>Uppercase hexadecimal SHA-256 signature string.</returns>
    public static string ComputeSignature(
        IReadOnlyList<string> inputPaths,
        int width,
        int height,
        DynamicCoverOptions options,
        string? fallbackTitle,
        IFileSystem fileSystem)
    {
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"v1|{width}x{height}|{options.GridStyle}|{options.FramingMode}|{Math.Clamp(options.MaxTileCount, 1, 4)}|{options.EnableFallbackOverlayText}");

        if (inputPaths.Count == 0)
        {
            sb.Append("|empty|").Append(fallbackTitle ?? string.Empty);
        }
        else
        {
            foreach (var path in inputPaths)
            {
                sb.Append('|').Append(path).Append(':');
                try
                {
                    sb.Append(fileSystem.GetLastWriteTimeUtc(path).Ticks.ToString(CultureInfo.InvariantCulture));
                }
                catch (IOException)
                {
                    sb.Append('0');
                }
            }
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(hash);
    }
}
