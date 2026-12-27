# MyJellyfin Portable (Windows x64)

> **Unofficial Personal Fork:** MyJellyfin is an unofficial personal fork of Jellyfin (`v12.4`). It is **not** affiliated with, endorsed by, or supported by the official Jellyfin team.

## Quick Start (First Run)
1. Extract this `.zip` to a writable folder on any Windows x64 PC (for example `D:\MyJellyfin-Portable\`). Avoid `C:\Program Files\`.
2. Double-click **`Start-Jellyfin-Portable.bat`**.
   - If Windows SmartScreen warns about an unrecognized app, click **More info → Run anyway**.
   - If Windows Firewall asks for access, allow it on **Private networks** so phones/TVs on your home Wi-Fi can connect.
3. Open a browser on the PC to **`http://localhost:8096`** and complete the setup wizard.
   - To connect from your phone or TV on the same Wi-Fi, find your PC's IPv4 address (`ipconfig` in Command Prompt) and enter **`http://YOUR-PC-IP:8096`**.

## Folder Layout
Everything personal stays neatly inside **`portable\`**, separate from replaceable program files:

```text
MyJellyfin-Portable-win-x64\
├── jellyfin.exe                  (self-contained server executable — no .NET install needed)
├── portable.txt                  (marker file enabling portable mode automatically)
├── Start-Jellyfin-Portable.bat   (double-click launcher)
├── Start-Jellyfin-Portable.ps1   (PowerShell launcher)
├── Update-Portable-Server.bat    (drag-and-drop safe updater)
├── Update-Portable-Server.ps1    (PowerShell updater with auto backup cleanup)
├── jellyfin-web\                 (custom web UI: Emby-style home sections & BookOsd reader)
├── ffmpeg\                       (bundled portable FFmpeg + FFprobe + license notice)
└── portable\                     (ALL user data — preserved during updates)
    ├── data\                     (jellyfin.db, metadata, collections, playlists)
    ├── config\                   (system.xml, encoding.xml, dynamiccovers.xml, users)
    ├── cache\                    (image & comic-page caches)
    ├── log\                      (server logs)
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

## Safe Upgrades & Automatic Backup Cleanup
1. Download the new release `.zip` and **extract** it to a temporary folder.
2. **Drag and drop** the extracted new `MyJellyfin-Portable-win-x64` folder onto **`Update-Portable-Server.bat`** inside your existing installation (or run `Update-Portable-Server.ps1 -SourcePackageDir "D:\NewRelease\MyJellyfin-Portable-win-x64"`).
3. The updater automatically:
   - Stops your running portable `jellyfin.exe` cleanly.
   - Backs up **only** `portable\data\` and `portable\config\` into a sibling folder `..\MyJellyfin-Backups\backup-YYYYMMDD-HHMMSS\` (never copying your Movies, TV, or Books folders).
   - Replaces **only** program files (binaries, `jellyfin-web\`, `ffmpeg\`, launchers, READMEs) while leaving `portable\` untouched.
   - Restarts the server and checks `http://localhost:8096/System/Info/Public`.
   - **Only after the health check passes**, deletes older dated backups — keeping the **1** most recent backup by default (`-KeepBackups 0` deletes all old backups after a healthy start).
   - If the health check fails, **all backups are kept untouched** and a rollback warning is shown.

## Moving the Folder
You can move the entire `MyJellyfin-Portable-win-x64` folder to another drive or PC safely. Internal database paths use `%AppDataPath%` / `%MetadataPath%` tokens. If an external media folder (for example `D:\Movies`) moves to a different drive letter, Jellyfin logs a clear warning so you can update the library path in the Dashboard.

## License
- Jellyfin / MyJellyfin Server: GPL-2.0-or-later
- Jellyfin Web: GPL-2.0-or-later
- FFmpeg: GPL v3 (see `ffmpeg\LICENSE`)
- Releases & source code: `https://github.com/G4LV4N/jellyfin/releases`
