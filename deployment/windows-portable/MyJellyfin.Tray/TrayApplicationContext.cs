using System.Diagnostics;
using System.Drawing;

namespace MyJellyfin.Tray;

internal sealed class TrayApplicationContext : ApplicationContext
{
    private readonly string _baseDir;
    private readonly string _serverExe;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _statusItem;
    private readonly ToolStripMenuItem _openWebItem;
    private readonly ToolStripMenuItem _startItem;
    private readonly ToolStripMenuItem _stopItem;
    private readonly ToolStripMenuItem _restartItem;
    private readonly ToolStripMenuItem _startupItem;
    private readonly Icon _trayIcon;
    private readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(2) };
    private readonly System.Windows.Forms.Timer _statusTimer;
    private readonly RegisteredWaitHandle _shutdownWait;
    private readonly RegisteredWaitHandle _openUiWait;
    private readonly Control _uiMarshal;
    private readonly object _procLock = new();

    private Process? _serverProcess;
    private RotatingFileLogger? _stdoutLog;
    private RotatingFileLogger? _stderrLog;
    private ServerState _state = ServerState.Stopped;
    private bool _isExiting;
    private bool _isPolling;

    private enum ServerState
    {
        Stopped,
        Starting,
        Running
    }

    public TrayApplicationContext(string baseDir, EventWaitHandle shutdownEvent, EventWaitHandle openUiEvent)
    {
        _baseDir = baseDir;
        _serverExe = PortableConfig.GetServerExecutablePath(baseDir);

        // Hidden control used to marshal background ThreadPool callbacks cleanly onto the UI thread.
        _uiMarshal = new Control();
        _ = _uiMarshal.Handle;

        _trayIcon = LoadTrayIcon();

        _menu = new ContextMenuStrip
        {
            ShowCheckMargin = true,
            ShowImageMargin = false
        };

        _statusItem = new ToolStripMenuItem("Status: Stopped")
        {
            Enabled = false
        };
        _openWebItem = new ToolStripMenuItem("Open MyJellyfin", null, (_, _) => OpenWebUi());
        _startItem = new ToolStripMenuItem("Start Server", null, (_, _) => StartServer());
        _stopItem = new ToolStripMenuItem("Stop Server", null, async (_, _) => await StopServerAsync());
        _restartItem = new ToolStripMenuItem("Restart Server", null, async (_, _) => await RestartServerAsync());
        var openLogsItem = new ToolStripMenuItem("Open Logs Folder", null, (_, _) => OpenFolder(PortableConfig.GetLogsFolder(_baseDir)));
        var openDataItem = new ToolStripMenuItem("Open Data Folder", null, (_, _) => OpenFolder(PortableConfig.GetDataFolder(_baseDir)));
        _startupItem = new ToolStripMenuItem("Start with Windows", null, (_, _) => ToggleStartup())
        {
            CheckOnClick = false
        };
        var exitItem = new ToolStripMenuItem("Exit", null, async (_, _) => await ExitApplicationAsync());

        _menu.Items.Add(_statusItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_openWebItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_startItem);
        _menu.Items.Add(_stopItem);
        _menu.Items.Add(_restartItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(openLogsItem);
        _menu.Items.Add(openDataItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_startupItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(exitItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = _trayIcon,
            Text = "MyJellyfin — Starting...",
            ContextMenuStrip = _menu,
            Visible = true
        };
        _notifyIcon.DoubleClick += (_, _) => OpenWebUi();

        _shutdownWait = ThreadPool.RegisterWaitForSingleObject(
            shutdownEvent,
            (_, _) => BeginInvokeOnUi(async () => await ExitApplicationAsync()),
            null,
            Timeout.Infinite,
            executeOnlyOnce: false);

        _openUiWait = ThreadPool.RegisterWaitForSingleObject(
            openUiEvent,
            (_, _) => BeginInvokeOnUi(OpenWebUi),
            null,
            Timeout.Infinite,
            executeOnlyOnce: false);

        _statusTimer = new System.Windows.Forms.Timer { Interval = 2000 };
        _statusTimer.Tick += async (_, _) => await PollHealthAsync();

        // Sync Start with Windows checkmark and update path if the portable folder moved.
        bool moved = false;
        try
        {
            moved = StartupRegistry.RefreshIfMoved(out _);
            _startupItem.Checked = StartupRegistry.IsEnabled();
        }
        catch
        {
            _startupItem.Checked = false;
        }

        if (moved)
        {
            _notifyIcon.ShowBalloonTip(
                4000,
                "MyJellyfin Portable",
                "Updated 'Start with Windows' to this folder's new location.",
                ToolTipIcon.Info);
        }

        StartServer();
        _statusTimer.Start();
    }

    private void BeginInvokeOnUi(Action action)
    {
        if (_isExiting || _uiMarshal.IsDisposed || !_uiMarshal.IsHandleCreated)
        {
            return;
        }

        try
        {
            _uiMarshal.BeginInvoke(action);
        }
        catch
        {
            // Ignore shutdown races.
        }
    }

    private Icon LoadTrayIcon()
    {
        try
        {
            Icon? exeIcon = Icon.ExtractAssociatedIcon(PortableConfig.GetExecutablePath());
            if (exeIcon is not null)
            {
                return exeIcon;
            }
        }
        catch
        {
            // Fall back to default application icon.
        }

        return SystemIcons.Application;
    }

    private void StartServer()
    {
        lock (_procLock)
        {
            if (_serverProcess is not null && !_serverProcess.HasExited)
            {
                return;
            }
        }

        if (!File.Exists(_serverExe))
        {
            SetState(ServerState.Stopped);
            _notifyIcon.ShowBalloonTip(
                5000,
                "MyJellyfin Portable",
                $"Could not find jellyfin.exe in '{_baseDir}'.",
                ToolTipIcon.Error);
            return;
        }

        try
        {
            string logsDir = PortableConfig.GetLogsFolder(_baseDir);
            Directory.CreateDirectory(logsDir);

            _stdoutLog?.Dispose();
            _stderrLog?.Dispose();
            _stdoutLog = new RotatingFileLogger(Path.Combine(logsDir, "tray-stdout.log"));
            _stderrLog = new RotatingFileLogger(Path.Combine(logsDir, "tray-stderr.log"));

            var psi = new ProcessStartInfo
            {
                FileName = _serverExe,
                Arguments = "--portable",
                WorkingDirectory = _baseDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            var proc = new Process
            {
                StartInfo = psi,
                EnableRaisingEvents = true
            };
            proc.OutputDataReceived += (_, e) => _stdoutLog?.WriteLine(e.Data);
            proc.ErrorDataReceived += (_, e) => _stderrLog?.WriteLine(e.Data);
            proc.Exited += (_, _) =>
            {
                BeginInvokeOnUi(() =>
                {
                    if (!_isExiting)
                    {
                        SetState(ServerState.Stopped);
                    }
                });
            };

            if (!proc.Start())
            {
                proc.Dispose();
                SetState(ServerState.Stopped);
                return;
            }

            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            lock (_procLock)
            {
                _serverProcess = proc;
            }

            SetState(ServerState.Starting);
        }
        catch (Exception ex)
        {
            SetState(ServerState.Stopped);
            _notifyIcon.ShowBalloonTip(
                5000,
                "MyJellyfin Portable",
                $"Failed to start server: {ex.Message}",
                ToolTipIcon.Error);
        }
    }

    private async Task StopServerAsync()
    {
        Process? proc;
        lock (_procLock)
        {
            proc = _serverProcess;
        }

        if (proc is null || proc.HasExited)
        {
            SetState(ServerState.Stopped);
            return;
        }

        _startItem.Enabled = false;
        _stopItem.Enabled = false;
        _restartItem.Enabled = false;
        _statusItem.Text = "Status: Stopping...";
        UpdateTooltip("MyJellyfin — Stopping...");

        await Task.Run(() => GracefulShutdown.StopProcessGracefully(proc, timeoutMs: 15000));

        lock (_procLock)
        {
            if (ReferenceEquals(_serverProcess, proc))
            {
                _serverProcess.Dispose();
                _serverProcess = null;
            }
        }

        _stdoutLog?.Dispose();
        _stderrLog?.Dispose();
        _stdoutLog = null;
        _stderrLog = null;

        SetState(ServerState.Stopped);
    }

    private async Task RestartServerAsync()
    {
        await StopServerAsync();
        if (!_isExiting)
        {
            StartServer();
        }
    }

    private async Task PollHealthAsync()
    {
        if (_isPolling || _isExiting)
        {
            return;
        }

        Process? proc;
        lock (_procLock)
        {
            proc = _serverProcess;
        }

        if (proc is null || proc.HasExited)
        {
            if (_state != ServerState.Stopped)
            {
                SetState(ServerState.Stopped);
            }

            return;
        }

        _isPolling = true;
        try
        {
            string url = $"{PortableConfig.GetWebUrl(_baseDir)}/System/Info/Public";
            using HttpResponseMessage resp = await _httpClient.GetAsync(url);
            if (resp.IsSuccessStatusCode)
            {
                SetState(ServerState.Running);
            }
            else if (_state == ServerState.Running)
            {
                SetState(ServerState.Starting);
            }
        }
        catch
        {
            if (_state == ServerState.Running)
            {
                SetState(ServerState.Starting);
            }
        }
        finally
        {
            _isPolling = false;
        }
    }

    private void SetState(ServerState state)
    {
        _state = state;
        int port = PortableConfig.GetInternalHttpPort(_baseDir);

        switch (state)
        {
            case ServerState.Running:
                _statusItem.Text = $"Status: Running (port {port})";
                UpdateTooltip($"MyJellyfin — Running (port {port})");
                _startItem.Enabled = false;
                _stopItem.Enabled = true;
                _restartItem.Enabled = true;
                _openWebItem.Enabled = true;
                break;
            case ServerState.Starting:
                _statusItem.Text = $"Status: Starting (port {port})...";
                UpdateTooltip($"MyJellyfin — Starting (port {port})");
                _startItem.Enabled = false;
                _stopItem.Enabled = true;
                _restartItem.Enabled = true;
                _openWebItem.Enabled = true;
                break;
            default:
                _statusItem.Text = "Status: Stopped";
                UpdateTooltip("MyJellyfin — Stopped");
                _startItem.Enabled = true;
                _stopItem.Enabled = false;
                _restartItem.Enabled = true;
                _openWebItem.Enabled = false;
                break;
        }
    }

    private void UpdateTooltip(string text)
    {
        // NotifyIcon.Text is limited to 63 characters on older Windows versions.
        _notifyIcon.Text = text.Length <= 63 ? text : text[..63];
    }

    private void OpenWebUi()
    {
        string url = PortableConfig.GetWebUrl(_baseDir);
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _notifyIcon.ShowBalloonTip(4000, "MyJellyfin Portable", $"Could not open browser: {ex.Message}", ToolTipIcon.Warning);
        }
    }

    private void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _notifyIcon.ShowBalloonTip(4000, "MyJellyfin Portable", $"Could not open folder: {ex.Message}", ToolTipIcon.Warning);
        }
    }

    private void ToggleStartup()
    {
        bool targetState = !_startupItem.Checked;
        try
        {
            StartupRegistry.SetEnabled(targetState);
            _startupItem.Checked = targetState;
        }
        catch (Exception ex)
        {
            _notifyIcon.ShowBalloonTip(
                4000,
                "MyJellyfin Portable",
                $"Could not update Start with Windows: {ex.Message}",
                ToolTipIcon.Error);
        }
    }

    private async Task ExitApplicationAsync()
    {
        if (_isExiting)
        {
            return;
        }

        _isExiting = true;
        _statusTimer.Stop();
        await StopServerAsync();
        _notifyIcon.Visible = false;
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _shutdownWait.Unregister(null);
            _openUiWait.Unregister(null);
            _statusTimer.Dispose();
            _httpClient.Dispose();
            _stdoutLog?.Dispose();
            _stderrLog?.Dispose();
            _notifyIcon.Dispose();
            _menu.Dispose();
            _trayIcon.Dispose();
            _uiMarshal.Dispose();
        }

        base.Dispose(disposing);
    }
}
