<div align="center">

<h1>
  <img src="PS4SaveViewer.App/Assets/app_icon.png" alt="PS4 Save Viewer Icon" width="56" align="absmiddle" />
  &nbsp;PS4 Save Viewer
</h1>

A Windows desktop viewer for PlayStation 4 save files
</div>

## Features

- **Easy Loading** — Drag and drop any PS4 save folder, USB backup, `param.sfo`, or `.bin` file into the window, or click **Scan Drives** to automatically find saves on connected USB drives.
- **Supports Both Save Formats** — Works with **decrypted saves** (Apollo / Save Wizard / FTP) and **encrypted PS4 USB exports** (`PS4\SAVEDATA\...`).
- **Game Name, Title ID & Region** — Shows the game title, `CUSA` / Title ID, region (`US`, `EU`, `JP`, `AS`, `KR`, `CN`), and save icon (`icon0.png` or fetched online).
- **Online Title & Icon Lookup** — Optionally resolves unknown Title IDs, exact regions, patch versions, and official game icons online with local caching for offline use.
- **Detailed Save Inspector** — View Account ID, save slot, size, timestamps, all `PARAM.SFO` entries, `.bin` sealed key details, and file contents with a built-in hex preview.
- **Search, Filter & Export** — Filter saves by game name, Title ID, Account ID, region, or format, and export reports to **JSON** or **CSV**.
- **Light & Dark Mode** — Automatically matches your Windows theme or lets you switch manually under **`•••` → `Appearance`** (`Light mode`, `Dark mode`, `System`).

## Requirements

- Windows 10 / 11
- [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (for running) or .NET 10 SDK (for building from source)

## Running

Double-click `PS4SaveViewer.exe` (keep `PS4SaveViewer.dll`, `PS4SaveViewer.Core.dll`, `PS4SaveViewer.deps.json`, and `PS4SaveViewer.runtimeconfig.json` in the same folder, or publish a single-file `.exe` using the command below).

## Building from Source

```powershell
dotnet build PS4SaveViewer.App\PS4SaveViewer.App.csproj -c Release
dotnet run --project PS4SaveViewer.App\PS4SaveViewer.App.csproj -c Release
```

### Publish a Single-File `.exe` (for GitHub Releases)

```powershell
dotnet publish PS4SaveViewer.App\PS4SaveViewer.App.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=None -o publish\win-x64
```

## Running Tests

```powershell
dotnet run --project PS4SaveViewer.Tests\PS4SaveViewer.Tests.csproj -c Release
```
