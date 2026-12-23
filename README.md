<div align="center">

<h1>
  <img src="PS4SaveViewer.App/Assets/app_icon.png" alt="PS4 Save Viewer Icon" width="56" align="absmiddle" />
  &nbsp;PS4 Save Viewer
</h1>

A Windows desktop viewer for PlayStation 4 save files
</div>

## Features

- **Easy Loading** — Drag and drop any PS4 save folder, modded save `.zip`, USB backup, `param.sfo`, or `.bin` file into the window, click **Scan Drives** for USB drives, or click **Connect PS4** to view HDD & Fake USB saves over LAN (GoldHEN FTP).
- **Supports Both Save Formats** — Works with **decrypted saves** (Apollo / Save Wizard / FTP) and **encrypted PS4 USB exports** (`PS4\SAVEDATA\...`).
- **PS4 Fake USB & Batch Transfers** — Click **`+`** to send a save folder, `.zip` archive, or multiple selected saves directly to `/data/fakeusb/PS4/APOLLO/` on your PS4 (with game title, Title ID, region, MB size, and thumbnail preview), or download multiple PS4 saves (or an entire game group) back to your PC.
- **Decrypt PS4 Saves via Payload** — Right-click an encrypted PS4 HDD save to send the built-in GoldHEN BinLoader decryption payload, mount and dump decrypted save files to `/data/decryptedSaves` on your PS4, and download them to your PC.
- **Convert Save Region (Experimental)** — Select a decrypted save and click **Convert Region** to swap its PS4 container (`PARAM.SFO`, `keystone`, `icon0.png`) using a dummy save from another region *(experimental — compatibility varies by game)*.
- **1-Click ZIP Backups & Sync Check** — Export any save as an organized `.zip` (`Game [TitleID] [Region] [Slot] [Date].zip`) or compare PS4 saves against a PC backup folder to spot unbacked-up or newer saves (`BACKED UP`, `NEWER ON PS4`, `NEWER ON PC`, `NOT ON PC`).
- **Group by Game** — Switch between **All Saves** and **By Game** to collapse saves into game folders and click a game to view all saves for that Title ID.
- **Personal Save Notes & Right-Click Actions** — Add searchable personal notes to any save (`Edit Note...`) and use the right-click context menu for quick actions (send, download, backup as ZIP, copy Title ID, inspect online, or delete).
- **Game Name, Title ID & Region** — Shows the game title, `CUSA` / Title ID, region (`US`, `EU`, `JP`, `AS`, `KR`, `CN`), and save icon (`icon0.png` or fetched online).
- **Online Title & Icon Lookup** — Optionally resolves unknown Title IDs, exact regions, patch versions, and official game icons online with local caching for offline use.
- **Detailed Save Inspector** — View Account ID, save slot, size, timestamps, all `PARAM.SFO` entries, `.bin` sealed key details, and file contents with a built-in hex preview.
- **Search, Filter & Export** — Filter saves by game name, Title ID, Account ID, notes, region, or format, and export reports to **JSON** or **CSV**.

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
