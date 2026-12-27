using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using System.Xml.XPath;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Books;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;

namespace MediaBrowser.Providers.Books.ComicInfo;

/// <summary>
/// ComicInfo reader supporting standard ComicRack and Komga-grade manga/comic fields.
/// </summary>
public static class ComicInfoReader
{
    /// <summary>
    /// Filename to check for comic metadata either next to the comic file or inside the archive.
    /// </summary>
    public const string ComicRackMetaFile = "ComicInfo.xml";

    /// <summary>
    /// Read comic book metadata.
    /// </summary>
    /// <param name="xml">The XDocument to read for comic metadata.</param>
    /// <returns>The resulting book.</returns>
    public static Book? ReadComicBookMetadata(XDocument xml)
    {
        return ReadComicBookMetadata(xml, out _);
    }

    /// <summary>
    /// Read comic book metadata along with extended fields that have no native Jellyfin SQLite columns.
    /// </summary>
    /// <param name="xml">The XDocument to read for comic metadata.</param>
    /// <param name="extendedMetadata">Outputs the parsed extended metadata record.</param>
    /// <returns>The resulting book, or <c>null</c> if no metadata was found.</returns>
    public static Book? ReadComicBookMetadata(XDocument xml, out BookExtendedMetadata extendedMetadata)
    {
        var book = new Book();
        var ext = new BookExtendedMetadata();
        var hasFoundMetadata = false;

        var isManga = false;

        hasFoundMetadata |= ReadStringInto(xml, "ComicInfo/Title", title => book.Name = title);
        hasFoundMetadata |= ReadStringInto(xml, "ComicInfo/Manga", manga =>
        {
            var trimmed = manga.Trim();
            if (trimmed.Equals("YesAndRightToLeft", StringComparison.OrdinalIgnoreCase))
            {
                isManga = true;
            }
            else if (trimmed.Equals("Yes", StringComparison.OrdinalIgnoreCase))
            {
                isManga = true;
            }
        });

        ext.IsManga = isManga;
        ext.ReadingDirection = isManga
            ? BookReadingDirection.RightToLeft
            : BookReadingDirection.Standard;

        hasFoundMetadata |= ReadStringInto(xml, "ComicInfo/Series", series => book.SeriesName = series);

        hasFoundMetadata |= ReadStringInto(xml, "ComicInfo/Number", rawNumber =>
        {
            var trimmed = rawNumber.Trim();
            ext.NumberText = trimmed;
            if (decimal.TryParse(trimmed, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var decNum))
            {
                ext.DecimalNumber = decNum;
                // Truncate integer index for native sorting while keeping exact decimal in sidecar metadata
                book.IndexNumber = (int)Math.Floor(decNum);
            }
            else if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var intNum))
            {
                ext.DecimalNumber = intNum;
                book.IndexNumber = intNum;
            }
        });

        hasFoundMetadata |= ReadIntInto(xml, "ComicInfo/Volume", volume =>
        {
            book.ParentIndexNumber = volume;
            ext.Volume = volume;
        });

        hasFoundMetadata |= ReadIntInto(xml, "ComicInfo/Count", count => ext.Count = count);
        hasFoundMetadata |= ReadIntInto(xml, "ComicInfo/PageCount", pageCount => ext.PageCount = pageCount);

        hasFoundMetadata |= ReadStringInto(xml, "ComicInfo/Summary", summary => book.Overview = summary);
        hasFoundMetadata |= ReadIntInto(xml, "ComicInfo/Year", year => book.ProductionYear = year);
        hasFoundMetadata |= ReadThreePartDateInto(xml, "ComicInfo/Year", "ComicInfo/Month", "ComicInfo/Day", dateTime => book.PremiereDate = dateTime);

        hasFoundMetadata |= ReadCommaSeparatedStringsInto(xml, "ComicInfo/Genre", genres =>
        {
            foreach (var genre in genres)
            {
                book.AddGenre(genre);
            }
        });

        hasFoundMetadata |= ReadCommaSeparatedStringsInto(xml, "ComicInfo/Tags", tags =>
        {
            foreach (var tag in tags)
            {
                book.AddTag(tag);
            }
        });

        var studios = new List<string>();
        hasFoundMetadata |= ReadStringInto(xml, "ComicInfo/Publisher", publisher => studios.Add(publisher.Trim()));
        hasFoundMetadata |= ReadStringInto(xml, "ComicInfo/Imprint", imprint =>
        {
            var trimmed = imprint.Trim();
            ext.Imprint = trimmed;
            if (!studios.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
            {
                studios.Add(trimmed);
            }
        });

        if (studios.Count > 0)
        {
            book.SetStudios(studios);
        }

        hasFoundMetadata |= ReadStringInto(xml, "ComicInfo/StoryArc", arc =>
        {
            ext.StoryArc = arc.Trim();
            book.AddTag($"arc:{arc.Trim()}");
        });

        hasFoundMetadata |= ReadStringInto(xml, "ComicInfo/StoryArcNumber", arcNum => ext.StoryArcNumber = arcNum.Trim());

        hasFoundMetadata |= ReadStringInto(xml, "ComicInfo/AgeRating", ageRating =>
        {
            var trimmed = ageRating.Trim();
            book.OfficialRating = trimmed;
            ext.AgeRating = trimmed;
        });

        hasFoundMetadata |= ReadStringInto(xml, "ComicInfo/Web", web =>
        {
            var trimmed = web.Trim();
            ext.Web = trimmed;
            TryExtractProviderIdsFromWeb(trimmed, book);
        });

        hasFoundMetadata |= ReadStringInto(xml, "ComicInfo/GTIN", gtin =>
        {
            var trimmed = gtin.Trim();
            ext.Isbn = trimmed;
            book.SetProviderId("ISBN", trimmed);
        });

        hasFoundMetadata |= ReadStringInto(xml, "ComicInfo/AlternateSeries", title =>
        {
            var trimmed = title.Trim();
            ext.AlternateSeries = trimmed;
            if (isManga)
            {
                // Software like ComicTagger uses AlternateSeries for the original-language manga series title
                book.OriginalTitle = trimmed;
            }
        });

        extendedMetadata = ext;
        return hasFoundMetadata ? book : null;
    }

    /// <summary>
    /// Read people metadata.
    /// </summary>
    /// <param name="xml">The XDocument to read for people metadata.</param>
    /// <param name="metadataResult">The metadata result to update.</param>
    public static void ReadPeopleMetadata(XDocument xml, MetadataResult<Book> metadataResult)
    {
        AddPeople(xml, "ComicInfo/Writer", PersonKind.Author, metadataResult);
        AddPeople(xml, "ComicInfo/Penciller", PersonKind.Penciller, metadataResult);
        AddPeople(xml, "ComicInfo/Inker", PersonKind.Inker, metadataResult);
        AddPeople(xml, "ComicInfo/Letterer", PersonKind.Letterer, metadataResult);
        AddPeople(xml, "ComicInfo/CoverArtist", PersonKind.CoverArtist, metadataResult);
        AddPeople(xml, "ComicInfo/Colourist", PersonKind.Colorist, metadataResult);
        AddPeople(xml, "ComicInfo/Colorist", PersonKind.Colorist, metadataResult);
        AddPeople(xml, "ComicInfo/Editor", PersonKind.Editor, metadataResult);
        AddPeople(xml, "ComicInfo/Translator", PersonKind.Translator, metadataResult);
    }

    private static readonly Lazy<HashSet<string>> ValidCultureNames = new(() =>
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var culture in CultureInfo.GetCultures(CultureTypes.AllCultures))
        {
            if (!string.IsNullOrEmpty(culture.Name))
            {
                set.Add(culture.Name);
            }

            if (!string.IsNullOrEmpty(culture.TwoLetterISOLanguageName))
            {
                set.Add(culture.TwoLetterISOLanguageName);
            }

            if (!string.IsNullOrEmpty(culture.ThreeLetterISOLanguageName))
            {
                set.Add(culture.ThreeLetterISOLanguageName);
            }
        }

        return set;
    });

    /// <summary>
    /// Read culture information safely (ignores invalid ISO codes instead of crashing or returning synthetic cultures).
    /// </summary>
    /// <param name="xml">The XDocument to read for metadata.</param>
    /// <param name="xPath">The path to search.</param>
    /// <param name="commitResult">The action to take after parsing all metadata.</param>
    public static void ReadCultureInfoInto(XDocument xml, string xPath, Action<CultureInfo> commitResult)
    {
        string? culture = null;

        if (!ReadStringInto(xml, xPath, value => culture = value))
        {
            return;
        }

        var trimmed = culture!.Trim();
        if (!ValidCultureNames.Value.Contains(trimmed))
        {
            return;
        }

        try
        {
            commitResult(CultureInfo.GetCultureInfo(trimmed));
        }
        catch (CultureNotFoundException)
        {
            // Ignore unrecognized language codes gracefully
        }
    }

    private static void AddPeople(XDocument xml, string xPath, PersonKind kind, MetadataResult<Book> metadataResult)
    {
        ReadCommaSeparatedStringsInto(xml, xPath, people =>
        {
            foreach (var person in people)
            {
                if (!string.IsNullOrWhiteSpace(person))
                {
                    metadataResult.AddPerson(new PersonInfo { Name = person, Type = kind });
                }
            }
        });
    }

    private static void TryExtractProviderIdsFromWeb(string webValue, Book book)
    {
        foreach (var token in webValue.Split([' ', '\n', '\r', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (token.Contains("comicvine.gamespot.com", StringComparison.OrdinalIgnoreCase))
            {
                var idx = token.LastIndexOf("4000-", StringComparison.OrdinalIgnoreCase);
                if (idx >= 0)
                {
                    var id = token[(idx + 5)..].TrimEnd('/');
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        book.SetProviderId("ComicVine", id);
                    }
                }
            }
            else if (token.Contains("books.google.", StringComparison.OrdinalIgnoreCase))
            {
                var idIdx = token.IndexOf("id=", StringComparison.OrdinalIgnoreCase);
                if (idIdx >= 0)
                {
                    var rest = token[(idIdx + 3)..];
                    var amp = rest.IndexOf('&', StringComparison.Ordinal);
                    var id = amp >= 0 ? rest[..amp] : rest;
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        book.SetProviderId("GoogleBooks", id);
                    }
                }
            }
        }
    }

    private static bool ReadStringInto(XDocument xml, string xPath, Action<string> commitResult)
    {
        var resultElement = xml.XPathSelectElement(xPath);

        if (resultElement is not null && !string.IsNullOrWhiteSpace(resultElement.Value))
        {
            commitResult(resultElement.Value);
            return true;
        }

        return false;
    }

    private static bool ReadCommaSeparatedStringsInto(XDocument xml, string xPath, Action<IEnumerable<string>> commitResult)
    {
        var resultElement = xml.XPathSelectElement(xPath);

        if (resultElement is null || string.IsNullOrWhiteSpace(resultElement.Value))
        {
            return false;
        }

        var splits = resultElement.Value
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (splits.Length < 1)
        {
            return false;
        }

        commitResult(splits);
        return true;
    }

    private static bool ReadIntInto(XDocument xml, string xPath, Action<int> commitResult)
    {
        var resultElement = xml.XPathSelectElement(xPath);

        if (resultElement is not null && !string.IsNullOrWhiteSpace(resultElement.Value))
        {
            return ParseInt(resultElement.Value, commitResult);
        }

        return false;
    }

    private static bool ReadThreePartDateInto(XDocument xml, string yearXPath, string monthXPath, string dayXPath, Action<DateTime> commitResult)
    {
        int year = 0;
        int month = 0;
        int day = 0;
        var hasYear = ReadIntInto(xml, yearXPath, num => year = num);
        ReadIntInto(xml, monthXPath, num => month = num);
        ReadIntInto(xml, dayXPath, num => day = num);

        if (!hasYear || year <= 0)
        {
            return false;
        }

        if (month <= 0)
        {
            month = 1;
        }

        if (day <= 0)
        {
            day = 1;
        }

        try
        {
            var dateTime = new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Unspecified);
            commitResult(dateTime);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    private static bool ParseInt(string input, Action<int> commitResult)
    {
        if (int.TryParse(input.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            commitResult(parsed);
            return true;
        }

        return false;
    }
}
