using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Books;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.IO;
using Microsoft.Extensions.Logging;

namespace MediaBrowser.Providers.Books.Mylar;

/// <summary>
/// Enriches books and comics with series-level metadata from a Mylar <c>series.json</c> file
/// in the series directory. Runs after issue-specific providers so issue metadata takes precedence.
/// </summary>
public sealed class MylarSeriesMetadataProvider : ILocalMetadataProvider<Book>, IHasItemChangeMonitor, IHasOrder
{
    private readonly IFileSystem _fileSystem;
    private readonly ILogger<MylarSeriesMetadataProvider> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="MylarSeriesMetadataProvider"/> class.
    /// </summary>
    /// <param name="fileSystem">Filesystem helper.</param>
    /// <param name="logger">Logger instance.</param>
    public MylarSeriesMetadataProvider(IFileSystem fileSystem, ILogger<MylarSeriesMetadataProvider> logger)
    {
        _fileSystem = fileSystem;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => "Mylar Series JSON";

    /// <inheritdoc />
    public int Order => 50;

    /// <inheritdoc />
    public async Task<MetadataResult<Book>> GetMetadata(ItemInfo info, IDirectoryService directoryService, CancellationToken cancellationToken)
    {
        var seriesJsonPath = MylarSeriesJsonReader.FindSeriesJsonPath(info.Path);
        if (seriesJsonPath is null)
        {
            return new MetadataResult<Book> { HasMetadata = false };
        }

        try
        {
            var fileInfo = new FileInfo(seriesJsonPath);
            if (fileInfo.Length > BookArchiveSafety.MaxMetadataBytes)
            {
                _logger.LogWarning("Skipping oversized series.json at {Path} ({Length} bytes)", seriesJsonPath, fileInfo.Length);
                return new MetadataResult<Book> { HasMetadata = false };
            }

            var json = await File.ReadAllTextAsync(seriesJsonPath, cancellationToken).ConfigureAwait(false);
            var parsed = MylarSeriesJsonReader.Parse(json, out var extended);
            if (parsed is null)
            {
                return new MetadataResult<Book> { HasMetadata = false };
            }

            parsed.Path = info.Path;
            BookExtendedMetadataStore.MergeAndSave(parsed.GetInternalMetadataPath(), extended);

            return new MetadataResult<Book>
            {
                Item = parsed,
                HasMetadata = true
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to parse series.json at {Path}", seriesJsonPath);
            return new MetadataResult<Book> { HasMetadata = false };
        }
    }

    /// <inheritdoc />
    public bool HasChanged(BaseItem item, IDirectoryService directoryService)
    {
        var seriesJsonPath = MylarSeriesJsonReader.FindSeriesJsonPath(item.Path);
        if (seriesJsonPath is null)
        {
            return false;
        }

        return _fileSystem.GetLastWriteTimeUtc(seriesJsonPath) > item.DateLastSaved;
    }
}
