<div align="center">

<h1>
  <img src="PS4SaveViewer.App/Assets/app_icon.png" alt="PS4 Save Viewer Icon" width="56" align="absmiddle" />
  &nbsp;PS4 Save Viewer
</h1>

A Windows desktop viewer for PlayStation 4 save files
</div>

## Features

- **Easy Loading** — Drag and drop any PS4 save folder, USB backup, `param.sfo`, or `.bin` file into the window, click **Scan Drives** for USB drives, or click **Connect PS4** to view HDD & Fake USB saves over LAN (GoldHEN FTP).
- **Supports Both Save Formats** — Works with **decrypted saves** (Apollo / Save Wizard / FTP) and **encrypted PS4 USB exports** (`PS4\SAVEDATA\...`).
- **PS4 Fake USB Transfer** — Click **`+`** (next to **Open Folder**) or **Send to PS4** to upload decrypted saves straight to `/data/fakeusb/PS4/APOLLO/` on your PS4 (creating directories automatically, with overwrite/rename prompts), or download saves from your PS4 back to your PC.
- **Group by Game** — Switch between **All Saves** and **By Game** to collapse saves into game folders and click a game to view all saves for that Title ID.
- **Game Name, Title ID & Region** — Shows the game title, `CUSA` / Title ID, region (`US`, `EU`, `JP`, `AS`, `KR`, `CN`), and save icon (`icon0.png` or fetched online).
- **Online Title & Icon Lookup** — Optionally resolves unknown Title IDs, exact regions, patch versions, and official game icons online with local caching for offline use.
- **Detailed Save Inspector** — View Account ID, save slot, size, timestamps, all `PARAM.SFO` entries, `.bin` sealed key details, and file contents with a built-in hex preview.
- **Search, Filter & Export** — Filter saves by game name, Title ID, Account ID, region, or format, and export reports to **JSON** or **CSV**.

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
