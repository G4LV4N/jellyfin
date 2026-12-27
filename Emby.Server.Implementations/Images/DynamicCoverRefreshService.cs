using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.IO;

namespace Emby.Server.Implementations.Images;

/// <summary>
/// Debounces dynamic cover refresh requests when collection or playlist <c>LinkedChildren</c>
/// membership changes rapidly (for example during bulk additions).
/// </summary>
public sealed class DynamicCoverRefreshService
{
    private static readonly ConcurrentDictionary<Guid, CancellationTokenSource> _sharedPending = new();

    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _pending;
    private readonly Action<Guid> _dispatchRefresh;

    /// <summary>
    /// Initializes a new instance of the <see cref="DynamicCoverRefreshService"/> class for isolated use or unit testing.
    /// </summary>
    /// <param name="dispatchRefresh">Callback invoked once the debounce window elapses for an item ID.</param>
    public DynamicCoverRefreshService(Action<Guid> dispatchRefresh)
    {
        _dispatchRefresh = dispatchRefresh ?? throw new ArgumentNullException(nameof(dispatchRefresh));
        _pending = new ConcurrentDictionary<Guid, CancellationTokenSource>();
    }

    /// <summary>
    /// Schedules a debounced metadata/dynamic-cover refresh for the specified collection or playlist.
    /// Repeated calls for the same item within <paramref name="debounceSeconds"/> coalesce into a single refresh.
    /// </summary>
    /// <param name="itemId">The collection or playlist ID.</param>
    /// <param name="providerManager">The provider manager.</param>
    /// <param name="fileSystem">The filesystem helper.</param>
    /// <param name="debounceSeconds">Debounce delay in seconds (clamped 1..60).</param>
    public static void ScheduleRefresh(
        Guid itemId,
        IProviderManager providerManager,
        IFileSystem fileSystem,
        int debounceSeconds = 3)
    {
        var delay = TimeSpan.FromSeconds(Math.Clamp(debounceSeconds, 1, 60));
        ScheduleInternal(_sharedPending, itemId, delay, id =>
        {
            providerManager.QueueRefresh(
                id,
                new MetadataRefreshOptions(new DirectoryService(fileSystem))
                {
                    ForceSave = true
                },
                RefreshPriority.High);
        });
    }

    /// <summary>
    /// Schedules a debounced refresh using this instance's dispatch callback.
    /// </summary>
    /// <param name="itemId">The item ID.</param>
    /// <param name="debounceDelay">Delay before invoking the callback.</param>
    public void Schedule(Guid itemId, TimeSpan debounceDelay)
    {
        ScheduleInternal(_pending, itemId, debounceDelay, _dispatchRefresh);
    }

    private static void ScheduleInternal(
        ConcurrentDictionary<Guid, CancellationTokenSource> pending,
        Guid itemId,
        TimeSpan delay,
        Action<Guid> dispatch)
    {
        var cts = new CancellationTokenSource();
        var previous = pending.AddOrUpdate(
            itemId,
            cts,
            (_, existing) =>
            {
                existing.Cancel();
                existing.Dispose();
                return cts;
            });

        if (!ReferenceEquals(previous, cts))
        {
            // Replaced cleanly; cts is now the active token source.
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delay, cts.Token).ConfigureAwait(false);
                if (pending.TryGetValue(itemId, out var current) && ReferenceEquals(current, cts))
                {
                    pending.TryRemove(itemId, out _);
                    dispatch(itemId);
                }
            }
            catch (OperationCanceledException)
            {
                // Expected when superseded by a newer membership edit during the debounce window.
            }
            finally
            {
                cts.Dispose();
            }
        });
    }
}
