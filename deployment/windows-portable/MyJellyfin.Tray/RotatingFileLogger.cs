using System.Text;

namespace MyJellyfin.Tray;

/// <summary>
/// Appends diagnostic lines to a small rotating log file inside portable\log\
/// so redirected stdout/stderr pipes never block and disk usage stays bounded.
/// </summary>
internal sealed class RotatingFileLogger : IDisposable
{
    private const long MaxBytes = 2 * 1024 * 1024; // 2 MB per file
    private readonly string _logPath;
    private readonly string _backupPath;
    private readonly object _lock = new();
    private StreamWriter? _writer;
    private bool _disposed;

    public RotatingFileLogger(string logPath)
    {
        _logPath = logPath;
        _backupPath = logPath + ".old";

        string? dir = Path.GetDirectoryName(logPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        OpenWriter();
    }

    public void WriteLine(string? line)
    {
        if (line is null)
        {
            return;
        }

        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                RotateIfNeeded();
                _writer?.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {line}");
                _writer?.Flush();
            }
            catch
            {
                // Never crash the tray launcher because a log write failed.
            }
        }
    }

    private void OpenWriter()
    {
        var stream = new FileStream(_logPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        _writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
        {
            AutoFlush = true
        };
    }

    private void RotateIfNeeded()
    {
        if (_writer?.BaseStream.Length < MaxBytes)
        {
            return;
        }

        _writer?.Dispose();
        _writer = null;

        try
        {
            if (File.Exists(_backupPath))
            {
                File.Delete(_backupPath);
            }

            if (File.Exists(_logPath))
            {
                File.Move(_logPath, _backupPath);
            }
        }
        catch
        {
            // Continue writing even if rotation could not move the old file.
        }

        OpenWriter();
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _writer?.Dispose();
            _writer = null;
        }
    }
}
