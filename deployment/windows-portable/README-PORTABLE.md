# Jellyfin Portable Mode (Windows x64)

## How to Enable Portable Mode
Use **any** of the following next to `jellyfin.exe`:
- Create an empty marker file named `portable.txt` (or `.portable`) in the same folder as `jellyfin.exe`, **or**
- Launch with `Start-Jellyfin-Portable.bat` / `Start-Jellyfin-Portable.ps1` (which pass `--portable`), **or**
- Set the environment variable `JELLYFIN_PORTABLE=true`.

Standard CLI flags (`-d`, `-c`, `-C`, `-l`, `-w`, `--ffmpeg`) and `JELLYFIN_*` environment variables always take higher priority than portable defaults.

## Folder Layout
All generated user data stays neatly inside `portable\` next to `jellyfin.exe`, separate from replaceable program files:

```text
Jellyfin-Portable\
├── jellyfin.exe                 (server executable)
├── portable.txt                 (optional marker file to auto-enable portable mode)
├── Start-Jellyfin-Portable.bat  (simple Windows launcher)
├── Start-Jellyfin-Portable.ps1  (PowerShell launcher)
├── jellyfin-web\                (web UI assets)
├── ffmpeg\                      (optional bundled ffmpeg.exe & ffprobe.exe, or ffmpeg\bin\)
└── portable\                    (ALL your data, safe to keep across upgrades)
    ├── data\                    (jellyfin.db, backups\, trickplay\)
    ├── config\                  (system.xml, encoding.xml, database.xml, logging*.json, users\)
    ├── cache\                   (images\, CACHEDIR.TAG)
    ├── log\                     (log_*.log)
    ├── temp\                    (scratch temp files & SQLITE_TMPDIR)
    ├── transcodes\              (default transcoding temp files)
    ├── metadata\                (internal metadata & artwork)
    ├── plugins\                 (installed plugins & plugin configs)
    └── root\                    (virtual library definitions)
```

Nothing is written to `%LOCALAPPDATA%\jellyfin`, `%PROGRAMDATA%`, or Windows `%TEMP%\jellyfin` when portable mode is active.

## FFmpeg & NVIDIA NVENC
Discovery order in portable mode:
1. `--ffmpeg` CLI flag or `JELLYFIN_FFMPEG_PATH` environment variable
2. Local `ffmpeg\ffmpeg.exe` (or `ffmpeg\bin\ffmpeg.exe`) next to `jellyfin.exe`
3. `<EncoderAppPath>` in `portable\config\encoding.xml` (if the file exists)
4. System `PATH`

`ffprobe.exe` is automatically resolved next to the selected `ffmpeg.exe`. Compiled-in hardware acceleration (including NVIDIA NVENC when supported by the FFmpeg build and host driver) works normally. If no FFmpeg binary is found, portable mode logs a warning and continues starting up with probing/transcoding disabled until FFmpeg is provided.

## Moving the Folder to Another Path or Drive Letter
- Internal database paths (`BaseItemImageInfos`, `User.ProfileImage`, `BaseItemEntity.Path`, `MediaStreamInfo.Path`) use `%AppDataPath%` / `%MetadataPath%` tokens so they automatically follow the folder after a move.
- Stale absolute `EncoderAppPath` or `TranscodingTempPath` entries in `portable\config\encoding.xml` trigger a warning and fall back cleanly instead of crashing startup.
- If an external media library path (for example `D:\Movies`) disappears after moving drives, Jellyfin logs a clear warning at startup and leaves the library entry untouched in the database so you can update the path in the Dashboard.

## Startup Modes (`--mode`)
- `MediaServer` (default): starts the full server.
- `SeedSystem`: initializes and seeds the SQLite database inside `portable\data\jellyfin.db`, then exits cleanly.
- `MigrateSystem`: applies pending database migrations inside `portable\data\jellyfin.db`, then exits cleanly.

## Safe Upgrades & Rollbacks
1. **Stop Jellyfin completely.**
2. **Back up `portable\`** (copy the folder somewhere safe before upgrading).
3. Replace the program files **outside** `portable\` (`jellyfin.exe`, DLLs, `jellyfin-web\`, and optionally `ffmpeg\`). Do **not** delete `portable\`.
4. Start Jellyfin again; new migrations run automatically on startup.
5. **To roll back:** stop Jellyfin, restore the previous program files **and** restore your backed-up `portable\` copy (especially `portable\data\jellyfin.db`). Never downgrade binaries against a newer migrated database without restoring the backup.
