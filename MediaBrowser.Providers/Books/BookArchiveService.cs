using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Extensions;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Books;
using MediaBrowser.Controller.Drawing;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Model.Drawing;
using MediaBrowser.Model.IO;
using MediaBrowser.Model.Net;
using Microsoft.Extensions.Logging;
using PDFtoImage;
using SharpCompress.Archives;

namespace MediaBrowser.Providers.Books;

/// <summary>
/// Shared implementation of <see cref="IBookArchiveService"/> for comics (CBZ/CBR/CB7/CBT) and PDF books.
/// Streams entries directly to disk cache with zip-slip, hidden-file, and decompression-bomb guards.
/// </summary>
public sealed class BookArchiveService : IBookArchiveService
{
    private const string CacheFolderName = "book-pages";
    private const string IndexFileName = "pages-index.json";

    private static readonly string[] CoverBaseNames = ["cover", "folder", "poster"];
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly IApplicationPaths _applicationPaths;
    private readonly IImageProcessor _imageProcessor;
    private readonly ILogger<BookArchiveService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="BookArchiveService"/> class.
    /// </summary>
    /// <param name="applicationPaths">Application paths for cache location.</param>
    /// <param name="imageProcessor">Image processor for measuring dimensions and resizing pages.</param>
    /// <param name="logger">Logger instance.</param>
    public BookArchiveService(
        IApplicationPaths applicationPaths,
        IImageProcessor imageProcessor,
        ILogger<BookArchiveService> logger)
    {
        _applicationPaths = applicationPaths;
        _imageProcessor = imageProcessor;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<BookArchivePagesResult?> GetPagesAsync(Book item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (string.IsNullOrWhiteSpace(item.Path) || !File.Exists(item.Path))
        {
            return null;
        }

        var ext = Path.GetExtension(item.Path);
        if (!BookArchiveSafety.SupportedComicExtensions.Contains(ext) && !string.Equals(ext, ".pdf", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var index = await GetOrBuildPageIndexAsync(item, cancellationToken).ConfigureAwait(false);
        if (index is null)
        {
            return null;
        }

        var extended = BookExtendedMetadataStore.Load(item.GetInternalMetadataPath());
        return new BookArchivePagesResult
        {
            ItemId = item.Id,
            PageCount = index.Pages.Count,
            ReadingDirection = extended.ReadingDirection,
            IsManga = extended.IsManga,
            Pages = index.Pages
        };
    }

    /// <inheritdoc />
    public async Task<(string FilePath, string ContentType)?> GetPageImageAsync(
        Book item,
        int pageIndex,
        int? maxWidth,
        string? format,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (pageIndex < 0 || string.IsNullOrWhiteSpace(item.Path) || !File.Exists(item.Path))
        {
            return null;
        }

        var ext = Path.GetExtension(item.Path);
        var isPdf = string.Equals(ext, ".pdf", StringComparison.OrdinalIgnoreCase);
        if (!BookArchiveSafety.SupportedComicExtensions.Contains(ext) && !isPdf)
        {
            return null;
        }

        var index = await GetOrBuildPageIndexAsync(item, cancellationToken).ConfigureAwait(false);
        if (index is null || pageIndex >= index.Pages.Count)
        {
            return null;
        }

        var pageInfo = index.Pages[pageIndex];
        var itemCacheDir = GetItemCacheDir(item.Id);
        Directory.CreateDirectory(itemCacheDir);

        var rawExt = isPdf ? ".png" : Path.GetExtension(pageInfo.FileName);
        if (string.IsNullOrEmpty(rawExt))
        {
            rawExt = ".png";
        }

        var rawCachePath = Path.Join(itemCacheDir, $"p{pageIndex:D5}-orig{rawExt.ToLowerInvariant()}");
        if (!File.Exists(rawCachePath))
        {
            if (isPdf)
            {
                await RenderPdfPageToFileAsync(item.Path, pageIndex, rawCachePath, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var extracted = await ExtractComicPageToFileAsync(item.Path, pageInfo.FileName, rawCachePath, cancellationToken).ConfigureAwait(false);
                if (!extracted)
                {
                    return null;
                }
            }
        }

        // Measure and persist real dimensions once extracted
        if (pageInfo.Width <= 0 || pageInfo.Height <= 0)
        {
            try
            {
                var dims = _imageProcessor.GetImageDimensions(rawCachePath);
                if (dims.Width > 0 && dims.Height > 0)
                {
                    pageInfo.Width = dims.Width;
                    pageInfo.Height = dims.Height;
                    await SavePageIndexAsync(itemCacheDir, index, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not measure page dimensions for {Path}", rawCachePath);
            }
        }

        var requestedFormat = ParseRequestedFormat(format);
        var needsResize = maxWidth.HasValue && maxWidth.Value > 0 && (pageInfo.Width <= 0 || pageInfo.Width > maxWidth.Value);
        var needsConvert = requestedFormat.HasValue && !rawExt.Equals("." + requestedFormat.Value.ToString(), StringComparison.OrdinalIgnoreCase);

        if (!needsResize && !needsConvert)
        {
            return (rawCachePath, MimeTypes.GetMimeType(rawCachePath));
        }

        var targetFormat = requestedFormat ?? GetImageFormatFromExtension(rawExt);
        var targetWidth = needsResize ? Math.Clamp(maxWidth!.Value, 64, 4096) : 0;
        var variantExt = "." + targetFormat.ToString().ToLowerInvariant();
        if (variantExt == ".jpg")
        {
            variantExt = ".jpeg";
        }

        var variantPath = Path.Join(itemCacheDir, $"p{pageIndex:D5}-w{targetWidth}{variantExt}");
        if (!File.Exists(variantPath))
        {
            var opts = new ImageProcessingOptions
            {
                ItemId = item.Id,
                Item = item,
                Image = new ItemImageInfo { Path = rawCachePath, Type = MediaBrowser.Model.Entities.ImageType.Primary },
                ImageIndex = 0,
                SupportedOutputFormats = [targetFormat],
                MaxWidth = targetWidth > 0 ? targetWidth : null,
                Quality = 88
            };

            var (processedPath, _, _) = await _imageProcessor.ProcessImage(opts).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(processedPath) && File.Exists(processedPath))
            {
                File.Copy(processedPath, variantPath, overwrite: true);
            }
            else
            {
                return (rawCachePath, MimeTypes.GetMimeType(rawCachePath));
            }
        }

        return (variantPath, MimeTypes.GetMimeType(variantPath));
    }

    /// <inheritdoc />
    public async Task<MemoryStream?> ReadInternalEntryAsync(string filePath, string entryFileName, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(filePath) || string.IsNullOrWhiteSpace(entryFileName) || !File.Exists(filePath))
        {
            return null;
        }

        if (!BookArchiveSafety.SupportedComicExtensions.Contains(Path.GetExtension(filePath)))
        {
            return null;
        }

        try
        {
            using Stream fileStream = AsyncFile.OpenRead(filePath);
            var archive = await ArchiveFactory.OpenAsyncArchive(fileStream, cancellationToken: cancellationToken).ConfigureAwait(false);
            await using (archive.ConfigureAwait(false))
            {
                var inspected = 0;
                await foreach (var entry in archive.EntriesAsync.ConfigureAwait(false))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (++inspected > BookArchiveSafety.MaxEntries)
                    {
                        _logger.LogWarning("Archive {Path} exceeded max entry limit ({MaxEntries})", filePath, BookArchiveSafety.MaxEntries);
                        return null;
                    }

                    if (entry.IsDirectory || !BookArchiveSafety.IsSafeEntryKey(entry.Key))
                    {
                        continue;
                    }

                    var keyFileName = Path.GetFileName(entry.Key!.Replace('\\', '/'));
                    if (!string.Equals(keyFileName, entryFileName, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (entry.Size > BookArchiveSafety.MaxMetadataBytes)
                    {
                        _logger.LogWarning("Metadata entry {Entry} in {Path} exceeded max size ({MaxBytes})", entry.Key, filePath, BookArchiveSafety.MaxMetadataBytes);
                        return null;
                    }

                    var memoryStream = new MemoryStream();
                    var entryStream = await entry.OpenEntryStreamAsync(cancellationToken).ConfigureAwait(false);
                    await using (entryStream.ConfigureAwait(false))
                    {
                        await BookArchiveSafety.CopyStreamWithLimitAsync(entryStream, memoryStream, BookArchiveSafety.MaxMetadataBytes, cancellationToken).ConfigureAwait(false);
                    }

                    memoryStream.Position = 0;
                    return memoryStream;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to safely read internal entry {Entry} from {Path}", entryFileName, filePath);
        }

        return null;
    }

    /// <inheritdoc />
    public async Task<(Stream Stream, ImageFormat Format)?> ExtractCoverAsync(Book item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (string.IsNullOrWhiteSpace(item.Path) || !File.Exists(item.Path))
        {
            return null;
        }

        var ext = Path.GetExtension(item.Path);
        if (string.Equals(ext, ".pdf", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var pdfStream = new MemoryStream();
#pragma warning disable CA1416
                using (var source = File.OpenRead(item.Path))
                {
                    Conversion.SavePng(pdfStream, source, page: 0);
                }
#pragma warning restore CA1416
                pdfStream.Position = 0;
                return (pdfStream, ImageFormat.Png);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to render cover page 1 from PDF {Path}", item.Path);
                return null;
            }
        }

        if (!BookArchiveSafety.SupportedComicExtensions.Contains(ext))
        {
            return null;
        }

        try
        {
            using Stream fileStream = AsyncFile.OpenRead(item.Path);
            var archive = await ArchiveFactory.OpenAsyncArchive(fileStream, cancellationToken: cancellationToken).ConfigureAwait(false);
            await using (archive.ConfigureAwait(false))
            {
                var candidates = new List<IArchiveEntry>();
                var inspected = 0;

                await foreach (var entry in archive.EntriesAsync.ConfigureAwait(false))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (++inspected > BookArchiveSafety.MaxEntries)
                    {
                        _logger.LogWarning("Archive {Path} exceeded max entry limit ({MaxEntries})", item.Path, BookArchiveSafety.MaxEntries);
                        break;
                    }

                    if (entry.IsDirectory || !BookArchiveSafety.IsValidImageEntry(entry.Key))
                    {
                        continue;
                    }

                    candidates.Add(entry);
                }

                if (candidates.Count == 0)
                {
                    return null;
                }

                var cover = FindPreferredCoverEntry(candidates)
                    ?? candidates.OrderBy(e => e.Key, NaturalSortComparer.Instance).First();

                if (cover.Size > BookArchiveSafety.MaxPageBytes)
                {
                    _logger.LogWarning("Cover entry {Entry} in {Path} exceeded max page size ({MaxBytes})", cover.Key, item.Path, BookArchiveSafety.MaxPageBytes);
                    return null;
                }

                var memoryStream = new MemoryStream();
                var coverStream = await cover.OpenEntryStreamAsync(cancellationToken).ConfigureAwait(false);
                await using (coverStream.ConfigureAwait(false))
                {
                    await BookArchiveSafety.CopyStreamWithLimitAsync(coverStream, memoryStream, BookArchiveSafety.MaxPageBytes, cancellationToken).ConfigureAwait(false);
                }

                memoryStream.Position = 0;
                return (memoryStream, GetImageFormatFromExtension(Path.GetExtension(cover.Key ?? ".png")));
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to extract cover from {Path}", item.Path);
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<int?> GetAccuratePageCountAsync(string filePath, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return null;
        }

        var ext = Path.GetExtension(filePath);
        if (string.Equals(ext, ".pdf", StringComparison.OrdinalIgnoreCase))
        {
#pragma warning disable CA1416
            using var pdfStream = File.OpenRead(filePath);
            return Conversion.GetPageCount(pdfStream);
#pragma warning restore CA1416
        }

        if (!BookArchiveSafety.SupportedComicExtensions.Contains(ext))
        {
            return null;
        }

        using Stream fileStream = AsyncFile.OpenRead(filePath);
        var archive = await ArchiveFactory.OpenAsyncArchive(fileStream, cancellationToken: cancellationToken).ConfigureAwait(false);
        await using (archive.ConfigureAwait(false))
        {
            var count = 0;
            var inspected = 0;
            await foreach (var entry in archive.EntriesAsync.ConfigureAwait(false))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (++inspected > BookArchiveSafety.MaxEntries)
                {
                    break;
                }

                if (!entry.IsDirectory && BookArchiveSafety.IsValidImageEntry(entry.Key))
                {
                    count++;
                }
            }

            return count;
        }
    }

    private static IArchiveEntry? FindPreferredCoverEntry(IReadOnlyList<IArchiveEntry> entries)
    {
        foreach (var baseName in CoverBaseNames)
        {
            var match = entries
                .Where(e =>
                {
                    var nameWithoutExt = Path.GetFileNameWithoutExtension(e.Key?.Replace('\\', '/'));
                    return string.Equals(nameWithoutExt, baseName, StringComparison.OrdinalIgnoreCase);
                })
                .OrderBy(e => e.Key, NaturalSortComparer.Instance)
                .FirstOrDefault();

            if (match is not null)
            {
                return match;
            }
        }

        return null;
    }

    private async Task<CachedPageIndex?> GetOrBuildPageIndexAsync(Book item, CancellationToken cancellationToken)
    {
        var fileInfo = new FileInfo(item.Path);
        var itemCacheDir = GetItemCacheDir(item.Id);
        var indexPath = Path.Join(itemCacheDir, IndexFileName);

        if (File.Exists(indexPath))
        {
            try
            {
                var json = await File.ReadAllTextAsync(indexPath, cancellationToken).ConfigureAwait(false);
                var existing = JsonSerializer.Deserialize<CachedPageIndex>(json, JsonOptions);
                if (existing is not null
                    && existing.SourceLength == fileInfo.Length
                    && existing.SourceLastWriteUtcTicks == fileInfo.LastWriteTimeUtc.Ticks)
                {
                    return existing;
                }
            }
            catch (Exception)
            {
                // Rebuild index on corrupt cache file
            }
        }

        // Source file changed or index missing: clear stale cache safely
        if (Directory.Exists(itemCacheDir))
        {
            try
            {
                Directory.Delete(itemCacheDir, recursive: true);
            }
            catch (IOException)
            {
            }
        }

        Directory.CreateDirectory(itemCacheDir);
        var pages = new List<BookArchivePageInfo>();
        var ext = Path.GetExtension(item.Path);

        if (string.Equals(ext, ".pdf", StringComparison.OrdinalIgnoreCase))
        {
#pragma warning disable CA1416
            using var pdfStream = File.OpenRead(item.Path);
            var count = Conversion.GetPageCount(pdfStream);
#pragma warning restore CA1416
            for (var i = 0; i < count; i++)
            {
                pages.Add(new BookArchivePageInfo
                {
                    Index = i,
                    FileName = $"page-{i + 1:D4}.png",
                    ContentType = "image/png"
                });
            }
        }
        else
        {
            using Stream fileStream = AsyncFile.OpenRead(item.Path);
            var archive = await ArchiveFactory.OpenAsyncArchive(fileStream, cancellationToken: cancellationToken).ConfigureAwait(false);
            await using (archive.ConfigureAwait(false))
            {
                var rawEntries = new List<(string Key, long Size)>();
                var inspected = 0;

                await foreach (var entry in archive.EntriesAsync.ConfigureAwait(false))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (++inspected > BookArchiveSafety.MaxEntries)
                    {
                        _logger.LogWarning("Archive {Path} exceeded max entry limit ({MaxEntries})", item.Path, BookArchiveSafety.MaxEntries);
                        break;
                    }

                    if (!entry.IsDirectory && BookArchiveSafety.IsValidImageEntry(entry.Key))
                    {
                        rawEntries.Add((entry.Key!, entry.Size));
                    }
                }

                var sorted = rawEntries.OrderBy(e => e.Key, NaturalSortComparer.Instance).ToList();
                for (var i = 0; i < sorted.Count; i++)
                {
                    pages.Add(new BookArchivePageInfo
                    {
                        Index = i,
                        FileName = sorted[i].Key,
                        ContentType = MimeTypes.GetMimeType(sorted[i].Key),
                        SizeBytes = sorted[i].Size
                    });
                }
            }
        }

        var built = new CachedPageIndex
        {
            SourceLength = fileInfo.Length,
            SourceLastWriteUtcTicks = fileInfo.LastWriteTimeUtc.Ticks,
            Pages = pages
        };

        await SavePageIndexAsync(itemCacheDir, built, cancellationToken).ConfigureAwait(false);
        return built;
    }

    private async Task<bool> ExtractComicPageToFileAsync(string archivePath, string entryKey, string destPath, CancellationToken cancellationToken)
    {
        if (!BookArchiveSafety.IsSafeEntryKey(entryKey))
        {
            return false;
        }

        using Stream fileStream = AsyncFile.OpenRead(archivePath);
        var archive = await ArchiveFactory.OpenAsyncArchive(fileStream, cancellationToken: cancellationToken).ConfigureAwait(false);
        await using (archive.ConfigureAwait(false))
        {
            await foreach (var entry in archive.EntriesAsync.ConfigureAwait(false))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (entry.IsDirectory || !string.Equals(entry.Key, entryKey, StringComparison.Ordinal))
                {
                    continue;
                }

                if (entry.Size > BookArchiveSafety.MaxPageBytes)
                {
                    throw new InvalidDataException($"Page entry '{entryKey}' exceeded maximum allowed size of {BookArchiveSafety.MaxPageBytes} bytes.");
                }

                var tempPath = destPath + ".tmp";
                var entryStream = await entry.OpenEntryStreamAsync(cancellationToken).ConfigureAwait(false);
                await using (entryStream.ConfigureAwait(false))
                {
                    var output = File.Create(tempPath);
                    await using (output.ConfigureAwait(false))
                    {
                        await BookArchiveSafety.CopyStreamWithLimitAsync(entryStream, output, BookArchiveSafety.MaxPageBytes, cancellationToken).ConfigureAwait(false);
                    }
                }

                File.Move(tempPath, destPath, overwrite: true);
                return true;
            }
        }

        return false;
    }

    private static Task RenderPdfPageToFileAsync(string pdfPath, int pageIndex, string destPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tempPath = destPath + ".tmp";
#pragma warning disable CA1416
        using (var source = File.OpenRead(pdfPath))
        using (var output = File.Create(tempPath))
        {
            Conversion.SavePng(output, source, page: pageIndex);
        }
#pragma warning restore CA1416
        File.Move(tempPath, destPath, overwrite: true);
        return Task.CompletedTask;
    }

    private string GetItemCacheDir(Guid itemId)
        => Path.Join(_applicationPaths.CachePath, CacheFolderName, itemId.ToString("N"));

    private static async Task SavePageIndexAsync(string itemCacheDir, CachedPageIndex index, CancellationToken cancellationToken)
    {
        var indexPath = Path.Join(itemCacheDir, IndexFileName);
        var tempPath = indexPath + ".tmp";
        var json = JsonSerializer.Serialize(index, JsonOptions);
        await File.WriteAllTextAsync(tempPath, json, cancellationToken).ConfigureAwait(false);
        File.Move(tempPath, indexPath, overwrite: true);
    }

    private static ImageFormat? ParseRequestedFormat(string? format)
    {
        if (string.IsNullOrWhiteSpace(format))
        {
            return null;
        }

        return format.Trim().ToLowerInvariant() switch
        {
            "jpg" or "jpeg" => ImageFormat.Jpg,
            "png" => ImageFormat.Png,
            "webp" => ImageFormat.Webp,
            _ => null
        };
    }

    private static ImageFormat GetImageFormatFromExtension(string extension) => extension.ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => ImageFormat.Jpg,
        ".png" => ImageFormat.Png,
        ".webp" => ImageFormat.Webp,
        ".bmp" => ImageFormat.Bmp,
        ".gif" => ImageFormat.Gif,
        _ => ImageFormat.Png
    };

    private sealed class CachedPageIndex
    {
        public long SourceLength { get; set; }

        public long SourceLastWriteUtcTicks { get; set; }

        public List<BookArchivePageInfo> Pages { get; set; } = [];
    }
}
