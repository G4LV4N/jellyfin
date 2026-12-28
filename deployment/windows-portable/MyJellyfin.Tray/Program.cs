using System.Security.Cryptography;
using System.Text;

namespace MyJellyfin.Tray;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        string baseDir = PortableConfig.GetBaseDirectory();
        string instanceHash = ComputePathHash(baseDir);

        string mutexName = $@"Local\MyJellyfin.Tray.{instanceHash}";
        string shutdownEventName = $@"Local\MyJellyfin.Tray.Shutdown.{instanceHash}";
        string openUiEventName = $@"Local\MyJellyfin.Tray.OpenUi.{instanceHash}";

        bool isShutdownCommand = args.Any(a => string.Equals(a, "--shutdown", StringComparison.OrdinalIgnoreCase));
        bool isNoBrowser = args.Any(a => string.Equals(a, "--no-browser", StringComparison.OrdinalIgnoreCase));

        if (isShutdownCommand)
        {
            return SignalShutdownAndWait(mutexName, shutdownEventName);
        }

        using var singleInstanceMutex = new Mutex(initiallyOwned: true, mutexName, out bool createdNew);
        if (!createdNew)
        {
            // Another tray instance is already running for this exact portable folder.
            if (!isNoBrowser)
            {
                TrySignalEvent(openUiEventName);
            }

            return 0;
        }

        ApplicationConfiguration.Initialize();

        using var shutdownEvent = new EventWaitHandle(false, EventResetMode.AutoReset, shutdownEventName);
        using var openUiEvent = new EventWaitHandle(false, EventResetMode.AutoReset, openUiEventName);

        using var context = new TrayApplicationContext(baseDir, shutdownEvent, openUiEvent);
        Application.Run(context);
        return 0;
    }

    private static int SignalShutdownAndWait(string mutexName, string shutdownEventName)
    {
        if (!TrySignalEvent(shutdownEventName))
        {
            // No running tray instance for this folder.
            return 0;
        }

        // Wait up to 25 seconds for the tray app (and jellyfin.exe) to exit gracefully.
        var deadline = DateTime.UtcNow.AddSeconds(25);
        while (DateTime.UtcNow < deadline)
        {
            if (!Mutex.TryOpenExisting(mutexName, out var existing))
            {
                return 0;
            }

            existing.Dispose();
            Thread.Sleep(250);
        }

        return 1;
    }

    private static bool TrySignalEvent(string eventName)
    {
        if (EventWaitHandle.TryOpenExisting(eventName, out var handle))
        {
            using (handle)
            {
                handle.Set();
                return true;
            }
        }

        return false;
    }

    private static string ComputePathHash(string path)
    {
        string normalized = Path.GetFullPath(path)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .ToUpperInvariant();
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexString(hash)[..16];
    }
}
