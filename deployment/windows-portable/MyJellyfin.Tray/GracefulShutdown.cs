using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MyJellyfin.Tray;

internal static partial class GracefulShutdown
{
    private const uint CtrlCEvent = 0;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(uint dwProcessId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FreeConsole();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GenerateConsoleCtrlEvent(uint dwCtrlEvent, uint dwProcessGroupId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetConsoleCtrlHandler(IntPtr handlerRoutine, [MarshalAs(UnmanagedType.Bool)] bool add);

    /// <summary>
    /// Attempts to stop a console server process gracefully via CTRL_C_EVENT so SQLite flushes cleanly,
    /// waiting up to timeoutMs before force-killing as a last resort.
    /// </summary>
    public static bool StopProcessGracefully(Process process, int timeoutMs = 15000)
    {
        if (process.HasExited)
        {
            return true;
        }

        bool sentCtrlC = TrySendCtrlC((uint)process.Id);
        if (sentCtrlC && process.WaitForExit(timeoutMs))
        {
            return true;
        }

        // Secondary fallback if the process has a window handle.
        try
        {
            if (process.CloseMainWindow() && process.WaitForExit(3000))
            {
                return true;
            }
        }
        catch
        {
            // Ignore if no window handle exists.
        }

        // Last resort to avoid orphaned server processes.
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
            }
        }
        catch
        {
            // Process may have exited concurrently.
        }

        return process.HasExited;
    }

    private static bool TrySendCtrlC(uint processId)
    {
        bool attached = false;
        try
        {
            // Ensure this tray process itself does not react to CTRL_C_EVENT.
            SetConsoleCtrlHandler(IntPtr.Zero, add: true);

            attached = AttachConsole(processId);
            if (!attached)
            {
                return false;
            }

            return GenerateConsoleCtrlEvent(CtrlCEvent, 0);
        }
        catch
        {
            return false;
        }
        finally
        {
            if (attached)
            {
                FreeConsole();
            }

            SetConsoleCtrlHandler(IntPtr.Zero, add: false);
        }
    }
}
