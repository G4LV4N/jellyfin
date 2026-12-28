using Microsoft.Win32;

namespace MyJellyfin.Tray;

internal static class StartupRegistry
{
    private const string RunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    internal const string ValueName = "MyJellyfinPortableTray";

    public static string GetQuotedExecutablePath()
    {
        // Always use Environment.ProcessPath so single-file apps never point at %Temp%\.net.
        return $"\"{PortableConfig.GetExecutablePath()}\"";
    }

    public static string? GetConfiguredCommand()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        return key?.GetValue(ValueName) as string;
    }

    public static bool IsEnabled()
    {
        return !string.IsNullOrWhiteSpace(GetConfiguredCommand());
    }

    public static void SetEnabled(bool enabled)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
        if (enabled)
        {
            key.SetValue(ValueName, GetQuotedExecutablePath(), RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }

    /// <summary>
    /// If autostart is enabled and points to a different path (for example, after moving the portable folder),
    /// update the Run entry to the current executable path and return true.
    /// </summary>
    public static bool RefreshIfMoved(out string? previousCommand)
    {
        previousCommand = GetConfiguredCommand();
        if (string.IsNullOrWhiteSpace(previousCommand))
        {
            return false;
        }

        string currentCommand = GetQuotedExecutablePath();
        if (string.Equals(previousCommand.Trim(), currentCommand.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        SetEnabled(true);
        return true;
    }
}
