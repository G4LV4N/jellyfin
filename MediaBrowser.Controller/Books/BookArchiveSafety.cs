using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace MediaBrowser.Controller.Books;

/// <summary>
/// Central security guardrails for inspecting comic and book archives (zip-slip, hidden OS metadata, decompression bombs).
/// </summary>
public static class BookArchiveSafety
{
    /// <summary>
    /// Maximum number of entries inspected inside a single archive.
    /// </summary>
    public const int MaxEntries = 50_000;

    /// <summary>
    /// Maximum allowed decompressed byte size for a single extracted page image (50 MB).
    /// </summary>
    public const long MaxPageBytes = 50L * 1024 * 1024;

    /// <summary>
    /// Maximum allowed decompressed byte size for an internal metadata XML/JSON file (2 MB).
    /// </summary>
    public const long MaxMetadataBytes = 2L * 1024 * 1024;

    /// <summary>
    /// Supported image file extensions for comic pages and covers.
    /// </summary>
    public static readonly IReadOnlySet<string> SupportedImageExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg",
        ".jpeg",
        ".png",
        ".webp",
        ".bmp",
        ".gif"
    };

    /// <summary>
    /// Supported comic archive file extensions.
    /// </summary>
    public static readonly IReadOnlySet<string> SupportedComicExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".cbz",
        ".cbr",
        ".cb7",
        ".cbt"
    };

    private static readonly string[] IgnoredFileNames = ["thumbs.db", "desktop.ini", ".ds_store"];

    /// <summary>
    /// Returns <c>true</c> if the archive entry key is safe and free of path traversal / zip-slip segments.
    /// </summary>
    /// <param name="entryKey">The raw archive entry key.</param>
    /// <returns><c>true</c> if safe; otherwise, <c>false</c>.</returns>
    public static bool IsSafeEntryKey(string? entryKey)
    {
        if (string.IsNullOrWhiteSpace(entryKey))
        {
            return false;
        }

        if (entryKey.Contains('\0', StringComparison.Ordinal))
        {
            return false;
        }

        var normalized = entryKey.Replace('\\', '/');
        if (normalized.StartsWith('/') || normalized.StartsWith("//", StringComparison.Ordinal))
        {
            return false;
        }

        // Reject Windows drive-letter prefixes such as "C:"
        if (normalized.Length >= 2 && char.IsAsciiLetter(normalized[0]) && normalized[1] == ':')
        {
            return false;
        }

        foreach (var segment in normalized.Split('/'))
        {
            if (segment is "..")
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Returns <c>true</c> if the archive entry is hidden OS junk (such as <c>__MACOSX</c>, <c>.DS_Store</c>, <c>Thumbs.db</c>, or dotfiles).
    /// </summary>
    /// <param name="entryKey">The archive entry key.</param>
    /// <returns><c>true</c> if the entry should be ignored; otherwise, <c>false</c>.</returns>
    public static bool IsIgnoredEntry(string? entryKey)
    {
        if (string.IsNullOrWhiteSpace(entryKey))
        {
            return true;
        }

        var normalized = entryKey.Replace('\\', '/');
        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            return true;
        }

        foreach (var segment in segments)
        {
            if (string.Equals(segment, "__MACOSX", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        var fileName = segments[^1];
        if (fileName.StartsWith('.'))
        {
            return true;
        }

        foreach (var ignored in IgnoredFileNames)
        {
            if (string.Equals(fileName, ignored, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns <c>true</c> if the entry key is safe, not ignored OS metadata, and has a supported image extension.
    /// </summary>
    /// <param name="entryKey">The archive entry key.</param>
    /// <returns><c>true</c> if this entry represents a readable comic page image.</returns>
    public static bool IsValidImageEntry(string? entryKey)
    {
        if (!IsSafeEntryKey(entryKey) || IsIgnoredEntry(entryKey))
        {
            return false;
        }

        var ext = Path.GetExtension(entryKey);
        return !string.IsNullOrEmpty(ext) && SupportedImageExtensions.Contains(ext);
    }

    /// <summary>
    /// Copies <paramref name="source"/> to <paramref name="destination"/> while enforcing a strict maximum byte limit
    /// to protect against decompression bombs even when archive headers report false sizes.
    /// </summary>
    /// <param name="source">Source stream.</param>
    /// <param name="destination">Destination stream.</param>
    /// <param name="maxBytes">Maximum allowed bytes.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Total bytes copied.</returns>
    /// <exception cref="InvalidDataException">Thrown if the stream exceeds <paramref name="maxBytes"/>.</exception>
    public static async Task<long> CopyStreamWithLimitAsync(
        Stream source,
        Stream destination,
        long maxBytes,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);

        var buffer = new byte[81920];
        long total = 0;

        while (true)
        {
            var read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return total;
            }

            total += read;
            if (total > maxBytes)
            {
                throw new InvalidDataException($"Archive entry exceeded maximum allowed decompressed size of {maxBytes} bytes.");
            }

            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }
    }
}
