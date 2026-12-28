using System.Xml.Linq;

namespace MyJellyfin.Tray;

internal static class PortableConfig
{
    public const int DefaultHttpPort = 8096;

    public static string GetBaseDirectory()
    {
        string? processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath))
        {
            string? dir = Path.GetDirectoryName(processPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                return dir;
            }
        }

        return AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    public static string GetExecutablePath()
    {
        return Environment.ProcessPath
            ?? Path.Combine(GetBaseDirectory(), "MyJellyfin.Tray.exe");
    }

    public static string GetPortableRoot(string baseDir) => Path.Combine(baseDir, "portable");

    public static string GetDataFolder(string baseDir) => Path.Combine(GetPortableRoot(baseDir), "data");

    public static string GetConfigFolder(string baseDir) => Path.Combine(GetPortableRoot(baseDir), "config");

    public static string GetLogsFolder(string baseDir) => Path.Combine(GetPortableRoot(baseDir), "log");

    public static string GetServerExecutablePath(string baseDir) => Path.Combine(baseDir, "jellyfin.exe");

    /// <summary>
    /// Reads InternalHttpPort from portable\config\network.xml (never deprecated HttpServerPortNumber).
    /// Falls back to 8096 when missing or invalid.
    /// </summary>
    public static int GetInternalHttpPort(string baseDir)
    {
        string networkXmlPath = Path.Combine(GetConfigFolder(baseDir), "network.xml");
        if (!File.Exists(networkXmlPath))
        {
            return DefaultHttpPort;
        }

        try
        {
            XDocument doc = XDocument.Load(networkXmlPath);
            string? rawPort = doc.Root?
                .Elements()
                .FirstOrDefault(e => string.Equals(e.Name.LocalName, "InternalHttpPort", StringComparison.OrdinalIgnoreCase))?
                .Value;

            if (int.TryParse(rawPort, out int port) && port is > 0 and <= 65535)
            {
                return port;
            }
        }
        catch
        {
            // Fall back safely if network.xml is mid-write or malformed.
        }

        return DefaultHttpPort;
    }

    public static string GetWebUrl(string baseDir) => $"http://localhost:{GetInternalHttpPort(baseDir)}";
}
