# MyJellyfin Portable (Windows x64)

> **Unofficial Personal Fork:** MyJellyfin is an unofficial personal fork of Jellyfin (`v12.4`). It is **not** affiliated with, endorsed by, or supported by the official Jellyfin team.

## Quick Start (First Run — No Command Window!)
1. Extract this `.zip` to a writable folder on any Windows x64 PC (for example `D:\MyJellyfin-Portable\`). Avoid `C:\Program Files\`.
2. Double-click **`MyJellyfin.Tray.exe`**.
   - **No command prompt window will appear.** Look for the MyJellyfin icon in your Windows System Tray (near the clock; you may need to click the `^` overflow arrow).
   - If Windows SmartScreen warns about an unrecognized app, click **More info → Run anyway**.
   - If Windows Firewall asks for access, allow it on **Private networks** so phones/TVs on your home Wi-Fi can connect.
3. Double-click the tray icon (or right-click → **Open MyJellyfin**) to open your browser to **`http://localhost:8096`** and complete the setup wizard.
   - To connect from your phone or TV on the same Wi-Fi, find your PC's IPv4 address (`ipconfig` in Command Prompt) and enter **`http://YOUR-PC-IP:8096`**.

## System Tray Controls
Right-click the MyJellyfin icon in the system tray for quick controls:
- **Status line:** Shows `Starting`, `Running (port 8096)`, or `Stopped`.
- **Open MyJellyfin:** Opens the Web UI in your default browser using the real `InternalHttpPort` from `portable\config\network.xml`.
- **Start Server / Stop Server / Restart Server:** Starts, gracefully stops (flushing `jellyfin.db` safely), or restarts the background server.
- **Open Logs Folder:** Opens `portable\log\` in File Explorer (including small rotating `tray-stdout.log` and `tray-stderr.log` crash logs).
- **Open Data Folder:** Opens `portable\data\` in File Explorer.
- **Start with Windows:** Checkmark toggle that adds/removes a user-level Windows Run entry (`HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Run\MyJellyfinPortableTray`). **No administrator rights needed.** It launches automatically **after you sign in to Windows**. Unchecking it removes the entry cleanly. If you later move this portable folder and run `MyJellyfin.Tray.exe` from the new location, the startup path updates automatically.
- **Exit:** Gracefully shuts down `jellyfin.exe` first (waiting up to 15 seconds for SQLite to close cleanly), then exits the tray icon.

*Double-clicking `MyJellyfin.Tray.exe` a second time will NOT launch a duplicate server—it simply opens the Web UI in your browser.*

## Optional Troubleshooting Console Launcher
If you ever need to see live server console output directly, run **`troubleshooting\Start-Debug-Console.bat`**. Close `MyJellyfin.Tray.exe` first so two servers do not try to share the same `jellyfin.db`.

## Folder Layout
Everything personal stays neatly inside **`portable\`**, separate from replaceable program files:

```text
MyJellyfin-Portable-win-x64\
├── MyJellyfin.Tray.exe           (windowless System Tray launcher — recommended!)
├── jellyfin.exe                  (self-contained server executable — no .NET install needed)
├── portable.txt                  (marker file enabling portable mode automatically)
├── Update-Portable-Server.bat    (drag-and-drop safe updater)
├── Update-Portable-Server.ps1    (PowerShell updater with auto backup cleanup)
├── troubleshooting\
│   └── Start-Debug-Console.bat   (optional visible console launcher for debugging)
├── jellyfin-web\                 (custom web UI: Emby-style home sections & BookOsd reader)
├── ffmpeg\                       (bundled portable FFmpeg + FFprobe + license notice)
└── portable\                     (ALL user data — preserved during updates)
    ├── data\                     (jellyfin.db, metadata, collections, playlists)
    ├── config\                   (system.xml, network.xml, encoding.xml, dynamiccovers.xml)
    ├── cache\                    (image & comic-page caches)
    ├── log\                      (server logs + rotating tray stdout/stderr logs)
    ├── temp\                     (scratch temp files)
    ├── transcodes\               (temporary video transcode chunks)
    ├── metadata\                 (internal metadata & artwork)
    ├── plugins\                  (installed plugins)
    └── root\                     (virtual library definitions)
```

Nothing is written to `%LOCALAPPDATA%\jellyfin`, `%PROGRAMDATA%`, or Windows `%TEMP%\jellyfin`.

## Bundled FFmpeg & Hardware Acceleration
This package includes portable `ffmpeg.exe` and `ffprobe.exe` (FFmpeg 8.1.1 full build by Gyan.dev, licensed under GPL v3 — see `ffmpeg\LICENSE` and `ffmpeg\README.txt`).
Discovery order in portable mode:
1. `--ffmpeg` CLI flag or `JELLYFIN_FFMPEG_PATH`
2. Local `ffmpeg\ffmpeg.exe` (or `ffmpeg\bin\ffmpeg.exe`) beside `jellyfin.exe`
3. `<EncoderAppPath>` in `portable\config\encoding.xml`
4. System `PATH`

Hardware acceleration (including NVIDIA NVENC when supported by your GPU driver) works automatically.

## Safe Upgrades & Automatic Backup Cleanup (Including Upgrading from v1.0.0 / v1.0.1)
1. Download the new release `.zip` and **extract** it to a temporary folder.
2. Choose either method to update:
   - **Option A (Drag & drop):** Drag the extracted new `MyJellyfin-Portable-win-x64` folder (even if Windows nested it one folder deeper or the path contains spaces/parentheses) onto **`Update-Portable-Server.bat`** inside your existing installation.
   - **Option B (Double-click to browse):** Simply **double-click `Update-Portable-Server.bat`** and pick the extracted new folder using the Windows folder picker dialog.
3. The updater runs from a safe temporary copy (so it can update itself safely), writes a log file inside `..\MyJellyfin-Backups\update-YYYYMMDD-HHMMSS.log`, and automatically:
   - Gracefully shuts down `MyJellyfin.Tray.exe` (or `jellyfin.exe` if upgrading from v1.0.0).
   - Backs up **only** `portable\data\` and `portable\config\` into a sibling folder `..\MyJellyfin-Backups\backup-YYYYMMDD-HHMMSS\` (never copying your Movies, TV, or Books folders).
   - Replaces **only** program files (`MyJellyfin.Tray.exe`, server binaries, `jellyfin-web\`, `ffmpeg\`, updaters, READMEs) while leaving `portable\` untouched.
   - Restarts `MyJellyfin.Tray.exe` and checks `http://127.0.0.1:<InternalHttpPort>/System/Info/Public`.
   - **Only after the health check passes**, deletes older dated backups — keeping the **1** most recent backup by default (`-KeepBackups 0` deletes all old backups after a healthy start).
   - If the health check fails, **all backups are kept untouched** and a rollback warning is shown.
   - Always pauses at the end so you can read the result before closing the window.

> **One-time note for v1.0.0 / v1.0.1 users:** The older `Update-Portable-Server.bat` included in v1.0.0 and v1.0.1 had a Windows trailing-backslash quoting bug that caused drag-and-drop to close immediately. To move to **v1.0.2**, close MyJellyfin, copy all files **except** `portable\` from the new extracted folder into your existing installation (or copy `Update-Portable-Server.bat` and `Update-Portable-Server.ps1` first and run them). From v1.0.2 onward, drag-and-drop and double-click updating work normally.

## Moving the Folder
You can move the entire `MyJellyfin-Portable-win-x64` folder to another drive or PC safely. Internal database paths use `%AppDataPath%` / `%MetadataPath%` tokens. If an external media folder (for example `D:\Movies`) moves to a different drive letter, Jellyfin logs a clear warning so you can update the library path in the Dashboard. If **Start with Windows** was enabled before moving, launching `MyJellyfin.Tray.exe` from the new folder automatically updates the Windows startup entry.

## License
- Jellyfin / MyJellyfin Server: GPL-2.0-or-later
- Jellyfin Web: GPL-2.0-or-later
- FFmpeg: GPL v3 (see `ffmpeg\LICENSE`)
- Releases & source code: `https://github.com/G4LV4N/jellyfin/releases`
