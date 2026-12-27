using System;
using System.IO;
using System.Text.Json;
using MediaBrowser.Controller.Books;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Model.Entities;

namespace MediaBrowser.Providers.Books.Mylar;

/// <summary>
/// Parses Mylar <c>series.json</c> metadata files placed at a comic or manga series-folder level.
/// Supports both the standard <c>{ "metadata": { ... } }</c> wrapper and flat JSON objects.
/// </summary>
public static class MylarSeriesJsonReader
{
    /// <summary>
    /// Standard Mylar series metadata filename.
    /// </summary>
    public const string FileName = "series.json";

    /// <summary>
    /// Reads a Mylar <c>series.json</c> file into a <see cref="Book"/> template and <see cref="BookExtendedMetadata"/>.
    /// </summary>
    /// <param name="json">Raw JSON text.</param>
    /// <param name="extendedMetadata">Outputs extended metadata fields (status, total issues, imprint).</param>
    /// <returns>The parsed template book, or <c>null</c> if invalid/empty.</returns>
    public static Book? Parse(string json, out BookExtendedMetadata extendedMetadata)
    {
        extendedMetadata = new BookExtendedMetadata();
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var target = root.TryGetProperty("metadata", out var metaElement) && metaElement.ValueKind == JsonValueKind.Object
            ? metaElement
            : root;

        var book = new Book();
        var found = false;

        if (TryGetString(target, "name", out var name))
        {
            book.SeriesName = name;
            found = true;
        }

        if (TryGetString(target, "publisher", out var publisher))
        {
            book.AddStudio(publisher);
            found = true;
        }

        if (TryGetString(target, "imprint", out var imprint))
        {
            extendedMetadata.Imprint = imprint;
            book.AddStudio(imprint);
            found = true;
        }

        if (TryGetString(target, "description_formatted", out var descFormatted) || TryGetString(target, "description", out descFormatted))
        {
            book.Overview = descFormatted;
            found = true;
        }

        if (TryGetInt(target, "year", out var year) && year > 0)
        {
            book.ProductionYear = year;
            found = true;
        }

        if (TryGetInt(target, "total_issues", out var totalIssues) && totalIssues > 0)
        {
            extendedMetadata.Count = totalIssues;
            found = true;
        }

        if (TryGetString(target, "status", out var status))
        {
            extendedMetadata.SeriesStatus = status;
            found = true;
        }

        if (TryGetString(target, "comicid", out var comicId))
        {
            book.SetProviderId("ComicVine", comicId);
            found = true;
        }

        if (TryGetString(target, "url", out var url))
        {
            extendedMetadata.Web = url;
            found = true;
        }

        return found ? book : null;
    }

    /// <summary>
    /// Searches for a <c>series.json</c> file in the item's directory or its immediate parent directory.
    /// </summary>
    /// <param name="itemPath">Path to a book/comic file.</param>
    /// <returns>The path to <c>series.json</c> if found; otherwise, <c>null</c>.</returns>
    public static string? FindSeriesJsonPath(string? itemPath)
    {
        if (string.IsNullOrWhiteSpace(itemPath))
        {
            return null;
        }

        var dir = Path.GetDirectoryName(itemPath);
        if (!string.IsNullOrEmpty(dir))
        {
            var local = Path.Join(dir, FileName);
            if (File.Exists(local))
            {
                return local;
            }

            var parent = Path.GetDirectoryName(dir);
            if (!string.IsNullOrEmpty(parent))
            {
                var parentFile = Path.Join(parent, FileName);
                if (File.Exists(parentFile))
                {
                    return parentFile;
                }
            }
        }

        return null;
    }

    private static bool TryGetString(JsonElement obj, string propertyName, out string value)
    {
        value = string.Empty;
        if (!obj.TryGetProperty(propertyName, out var prop) || prop.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var str = prop.GetString();
        if (string.IsNullOrWhiteSpace(str))
        {
            return false;
        }

        value = str.Trim();
        return true;
    }

    private static bool TryGetInt(JsonElement obj, string propertyName, out int value)
    {
        value = 0;
        if (!obj.TryGetProperty(propertyName, out var prop))
        {
            return false;
        }

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out value))
        {
            return true;
        }

        return prop.ValueKind == JsonValueKind.String && int.TryParse(prop.GetString(), out value);
    }
}
