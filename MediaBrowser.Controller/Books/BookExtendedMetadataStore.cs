using System;
using System.IO;
using System.Text.Json;

namespace MediaBrowser.Controller.Books;

/// <summary>
/// Persists and reads <see cref="BookExtendedMetadata"/> as a lightweight <c>book-extended.json</c>
/// sidecar file inside each book's internal metadata directory.
/// </summary>
public static class BookExtendedMetadataStore
{
    /// <summary>
    /// Sidecar filename inside <c>InternalMetadataPath</c>.
    /// </summary>
    public const string FileName = "book-extended.json";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    /// <summary>
    /// Loads extended metadata for the specified internal metadata directory, or returns defaults if absent/invalid.
    /// </summary>
    /// <param name="internalMetadataPath">The item's internal metadata path.</param>
    /// <returns>The loaded <see cref="BookExtendedMetadata"/> or a default instance.</returns>
    public static BookExtendedMetadata Load(string? internalMetadataPath)
    {
        if (string.IsNullOrWhiteSpace(internalMetadataPath))
        {
            return new BookExtendedMetadata();
        }

        var path = Path.Join(internalMetadataPath, FileName);
        if (!File.Exists(path))
        {
            return new BookExtendedMetadata();
        }

        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<BookExtendedMetadata>(json, SerializerOptions) ?? new BookExtendedMetadata();
        }
        catch (Exception)
        {
            return new BookExtendedMetadata();
        }
    }

    /// <summary>
    /// Saves extended metadata atomically into the item's internal metadata directory.
    /// </summary>
    /// <param name="internalMetadataPath">The item's internal metadata path.</param>
    /// <param name="metadata">The metadata to save.</param>
    public static void Save(string? internalMetadataPath, BookExtendedMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        if (string.IsNullOrWhiteSpace(internalMetadataPath))
        {
            return;
        }

        Directory.CreateDirectory(internalMetadataPath);
        var targetPath = Path.Join(internalMetadataPath, FileName);
        var tempPath = targetPath + ".tmp";
        var json = JsonSerializer.Serialize(metadata, SerializerOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, targetPath, overwrite: true);
    }

    /// <summary>
    /// Merges non-null fields from <paramref name="incoming"/> into an existing extended metadata record and persists it.
    /// </summary>
    /// <param name="internalMetadataPath">The item's internal metadata path.</param>
    /// <param name="incoming">Incoming metadata values.</param>
    public static void MergeAndSave(string? internalMetadataPath, BookExtendedMetadata incoming)
    {
        ArgumentNullException.ThrowIfNull(incoming);
        var current = Load(internalMetadataPath);

        if (incoming.IsManga)
        {
            current.IsManga = true;
            current.ReadingDirection = BookReadingDirection.RightToLeft;
        }
        else if (incoming.ReadingDirection != BookReadingDirection.Standard)
        {
            current.ReadingDirection = incoming.ReadingDirection;
        }

        current.NumberText = incoming.NumberText ?? current.NumberText;
        current.DecimalNumber = incoming.DecimalNumber ?? current.DecimalNumber;
        current.Count = incoming.Count ?? current.Count;
        current.Volume = incoming.Volume ?? current.Volume;
        current.Imprint = incoming.Imprint ?? current.Imprint;
        current.StoryArc = incoming.StoryArc ?? current.StoryArc;
        current.StoryArcNumber = incoming.StoryArcNumber ?? current.StoryArcNumber;
        current.AgeRating = incoming.AgeRating ?? current.AgeRating;
        current.Web = incoming.Web ?? current.Web;
        current.AlternateSeries = incoming.AlternateSeries ?? current.AlternateSeries;
        current.SeriesStatus = incoming.SeriesStatus ?? current.SeriesStatus;
        current.Isbn = incoming.Isbn ?? current.Isbn;
        current.PageCount = incoming.PageCount ?? current.PageCount;

        Save(internalMetadataPath, current);
    }
}
