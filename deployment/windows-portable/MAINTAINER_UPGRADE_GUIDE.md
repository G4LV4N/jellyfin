# MyJellyfin Maintainer Upgrade Guide (3-Repo Workflow)

This guide explains how to rebase and release future updates across our three forks:
- `jellyfin` (`G4LV4N/jellyfin`, base `v12.4`)
- `jellyfin-web` (`G4LV4N/jellyfin-web`, base `v12.4`)
- `jellyfin-android` (`G4LV4N/jellyfin-android`, base `v2.7.3`)

## 1. Pulling Upstream Releases Safely
Inside each repo:
```powershell
git fetch --tags upstream
git checkout my-portable-fork
git rebase <new-upstream-tag>
```
Because custom changes are isolated in dedicated files (`PortableMode*`, `HomeLayout*`, `BookArchive*`, `offline/`), conflicts stay small and easy to resolve.

## 2. Building a New Portable Windows Release
1. Build web client:
   ```powershell
   Set-Location jellyfin-web
   npm.cmd run build:production
   ```
2. Publish server self-contained (`win-x64`, no PDB bloat):
   ```powershell
   Set-Location jellyfin
   dotnet publish Jellyfin.Server\Jellyfin.Server.csproj -c Release -r win-x64 --self-contained true -p:DebugType=none -p:DebugSymbols=false -o ..\release-package\MyJellyfin-Portable-win-x64
   ```
3. Copy `jellyfin-web\dist`, `deployment\windows-portable\*`, an empty `portable.txt`, and portable `ffmpeg\` (`ffmpeg.exe`, `ffprobe.exe`, `LICENSE`, `README.txt`).
4. Do **not** include a starter `portable\data\jellyfin.db` or `portable\config\`.
5. Compress into `release-package\MyJellyfin-Portable-<version>-win-x64.zip`.

## 3. Building a New Signed Android Release APK
1. Keep your personal keystore outside all Git repos (`MyJellyfin-Keys\myjellyfin-release.jks` + `signing.properties`).
2. Run:
   ```powershell
   Set-Location jellyfin-android
   powershell -ExecutionPolicy Bypass -File .\scripts\build-release-apk.ps1
   ```
   The script automatically increments `MyJellyfin-Keys\build-number.txt` so every APK has a strictly higher `versionCode` (required for in-place updates that preserve offline downloads).
3. Verify signature (`apksigner verify --verbose --print-certs`) and package ID (`aapt2 dump badging`).

## 4. Tagging & Publishing
1. Generate `SHA256SUMS.txt` for the `.zip` and `.apk`.
2. Commit and push `my-portable-fork` in all three repos.
3. Push matching release tags (e.g. `v12.4-myjellyfin-1.0.0`) to `origin` in all three repos.
4. Upload the `.zip`, `.apk`, and `SHA256SUMS.txt` to `https://github.com/G4LV4N/jellyfin/releases` with `RELEASE_NOTES.md`.
