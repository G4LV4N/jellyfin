using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.IO;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Emby.Server.Implementations.ScheduledTasks.Tasks;

/// <summary>
/// Scheduled Dashboard task that rebuilds missing or outdated dynamic covers for Collections and Playlists
/// while leaving manually uploaded or locked primary images untouched.
/// </summary>
public sealed class RebuildDynamicCoversTask : IScheduledTask
{
    private readonly ILibraryManager _libraryManager;
    private readonly IProviderManager _providerManager;
    private readonly IFileSystem _fileSystem;
    private readonly IConfigurationManager _configurationManager;
    private readonly ILogger<RebuildDynamicCoversTask> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="RebuildDynamicCoversTask"/> class.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="providerManager">The provider manager.</param>
    /// <param name="fileSystem">The filesystem helper.</param>
    /// <param name="configurationManager">The configuration manager.</param>
    /// <param name="logger">The logger.</param>
    public RebuildDynamicCoversTask(
        ILibraryManager libraryManager,
        IProviderManager providerManager,
        IFileSystem fileSystem,
        IConfigurationManager configurationManager,
        ILogger<RebuildDynamicCoversTask> logger)
    {
        _libraryManager = libraryManager;
        _providerManager = providerManager;
        _fileSystem = fileSystem;
        _configurationManager = configurationManager;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => "Rebuild Dynamic Covers";

    /// <inheritdoc />
    public string Key => "RebuildDynamicCovers";

    /// <inheritdoc />
    public string Description => "Rebuilds missing or outdated Emby-style collage covers for Collections and Playlists without overwriting custom uploaded images.";

    /// <inheritdoc />
    public string Category => "Maintenance";

    /// <inheritdoc />
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var options = _configurationManager.GetDynamicCoverOptions();
        if (!options.EnableAutoCovers)
        {
            _logger.LogInformation("Skipping dynamic cover rebuild because EnableAutoCovers is disabled in dynamiccovers.xml");
            progress.Report(100);
            return;
        }

        var items = _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.BoxSet, BaseItemKind.Playlist],
            Recursive = true
        });

        if (items.Count == 0)
        {
            progress.Report(100);
            return;
        }

        var directoryService = new DirectoryService(_fileSystem);
        var refreshOptions = new MetadataRefreshOptions(directoryService)
        {
            ForceSave = true,
            MetadataRefreshMode = MetadataRefreshMode.Default
        };

        var rebuiltCount = 0;
        var skippedCount = 0;

        for (var i = 0; i < items.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var item = items[i];
            var primary = item.GetImageInfo(ImageType.Primary, 0);
            if (Images.DynamicCoverHelper.IsProtectedPrimaryImage(item, primary, _fileSystem))
            {
                skippedCount++;
            }
            else
            {
                // Clear stored signature so outdated covers are freshly re-evaluated
                DynamicCoverMarker.RemoveState(item.GetInternalMetadataPath());
                await _providerManager.RefreshSingleItem(item, refreshOptions, cancellationToken).ConfigureAwait(false);
                rebuiltCount++;
            }

            progress.Report((i + 1) * 100.0 / items.Count);
        }

        _logger.LogInformation(
            "Dynamic cover rebuild finished: {RebuiltCount} checked/rebuilt, {SkippedCount} protected custom/locked skipped",
            rebuiltCount,
            skippedCount);
    }

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() => [];
}
