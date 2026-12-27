using System;
using System.Globalization;
using System.IO;
using System.Text;
using MediaBrowser.Model.Net;
using Microsoft.Net.Http.Headers;

namespace Jellyfin.Api.Helpers;

/// <summary>
/// Helpers for safe download filenames and byte-range resume validators.
/// </summary>
public static class DownloadResponseHelper
{
    private const int MaxFileNameLength = 200;

    /// <summary>
    /// Builds a sanitized cross-platform download filename while preserving a valid extension
    /// so Android external readers and the iOS Files app open downloaded items cleanly.
    /// </summary>
    /// <param name="itemPath">The source item file path, if available.</param>
    /// <param name="fallbackName">A fallback display name (for example <c>item.Name</c>).</param>
    /// <param name="mimeType">The resolved MIME type used to infer a missing extension.</param>
    /// <returns>A safe filename suitable for <c>Content-Disposition</c>.</returns>
    public static string SanitizeDownloadFileName(string? itemPath, string? fallbackName, string mimeType)
    {
        var rawFileName = string.IsNullOrWhiteSpace(itemPath)
            ? string.Empty
            : Path.GetFileName(itemPath);

        if (string.IsNullOrWhiteSpace(rawFileName))
        {
            rawFileName = fallbackName?.Trim() ?? string.Empty;
        }

        var ext = Path.GetExtension(rawFileName);
        var baseName = string.IsNullOrEmpty(ext)
            ? rawFileName
            : rawFileName[..^ext.Length];

        var sanitizedExt = SanitizeExtension(ext);
        if (string.IsNullOrEmpty(sanitizedExt) && !string.IsNullOrWhiteSpace(mimeType))
        {
            sanitizedExt = SanitizeExtension(MimeTypes.ToExtension(mimeType));
        }

        var sanitizedBase = SanitizeComponent(baseName);
        if (string.IsNullOrEmpty(sanitizedBase))
        {
            sanitizedBase = SanitizeComponent(fallbackName);
        }

        if (string.IsNullOrEmpty(sanitizedBase))
        {
            sanitizedBase = "download";
        }

        var maxBaseLength = Math.Max(1, MaxFileNameLength - sanitizedExt.Length);
        if (sanitizedBase.Length > maxBaseLength)
        {
            sanitizedBase = sanitizedBase[..maxBaseLength].TrimEnd(' ', '.');
            if (string.IsNullOrEmpty(sanitizedBase))
            {
                sanitizedBase = "download";
            }
        }

        return sanitizedBase + sanitizedExt;
    }

    /// <summary>
    /// Creates a fast, deterministic weak ETag from file length and UTC last-write timestamp
    /// without hashing multi-gigabyte media or comic archive files.
    /// </summary>
    /// <param name="fileInfo">The target file metadata.</param>
    /// <returns>A quoted <see cref="EntityTagHeaderValue"/> suitable for <c>If-Range</c> resume checks.</returns>
    public static EntityTagHeaderValue CreateFileETag(FileInfo fileInfo)
    {
        ArgumentNullException.ThrowIfNull(fileInfo);

        var rawTag = string.Create(
            CultureInfo.InvariantCulture,
            $"\"{fileInfo.Length:x}-{fileInfo.LastWriteTimeUtc.Ticks:x}\"");

        return new EntityTagHeaderValue(rawTag, isWeak: false);
    }

    private static string SanitizeExtension(string? extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
        {
            return string.Empty;
        }

        var trimmed = extension.Trim();
        if (!trimmed.StartsWith('.'))
        {
            trimmed = "." + trimmed;
        }

        var sb = new StringBuilder(trimmed.Length);
        sb.Append('.');
        for (var i = 1; i < trimmed.Length; i++)
        {
            var ch = trimmed[i];
            if (char.IsAsciiLetterOrDigit(ch) || ch == '-' || ch == '_')
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
        }

        return sb.Length > 1 ? sb.ToString() : string.Empty;
    }

    private static string SanitizeComponent(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (char.IsControl(ch) || ch is '"' or '<' or '>' or ':' or '/' or '\\' or '|' or '?' or '*')
            {
                continue;
            }

            sb.Append(ch);
        }

        return sb.ToString().Trim().Trim('.');
    }
}
