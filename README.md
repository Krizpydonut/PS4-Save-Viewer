<div align="center">

<img src="PS4SaveViewer.App/Assets/app_icon.png" alt="PS4 Save Viewer Icon" width="84" />

# PS4 Save Viewer

**A clean, fast Windows desktop manager and inspector for PlayStation 4 save files.**

<p>
  <a href="https://github.com/Krizpydonut/PS4-Save-Viewer/releases"><img src="https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011-0078D6?style=flat-square&logo=windows" alt="Windows 10/11" /></a>
  <a href="https://dotnet.microsoft.com/download/dotnet/10.0"><img src="https://img.shields.io/badge/.NET-10.0%20Desktop-512BD4?style=flat-square&logo=dotnet" alt=".NET 10" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-22C55E?style=flat-square" alt="MIT License" /></a>
</p>

<p>
  <a href="#highlights">Highlights</a> •
  <a href="#supported-formats">Supported Formats</a> •
  <a href="#quick-start">Quick Start</a> •
  <a href="#building-from-source">Building from Source</a>
</p>

</div>

---

## Highlights

### Inspect & Organize
- **Open Saves Any Way You Like** — Drag and drop save folders, `.zip` archives, USB exports, `param.sfo`, or `.bin` files, click **Scan Drives** for connected USBs, or **Connect PS4** over LAN.
- **Game Name, Title ID & Region** — Automatically identifies titles, `CUSA` / Title IDs, regions (`US`, `EU`, `JP`, `AS`, `KR`, `CN`), and save thumbnails (`icon0.png` or cached online lookup).
- **By Game View & Save Notes** — Switch between **All Saves** and **By Game** grouping, attach searchable personal notes (`Edit Note...`), and filter by title, region, Account ID, or format.
- **Deep Save Inspector** — View Account ID, slot names, timestamps, `PARAM.SFO` key tables, `.bin` sealed keys, file sizes, and a built-in hex preview, plus **JSON** / **CSV** export.
- **Adaptive UI** — Supports **Light**, **Dark**, and **System** theme modes.

### PS4 FTP, Fake USB & Payload Decryption *(GoldHEN)*
- **Browse PS4 Saves Over LAN** — Connect to GoldHEN FTP (default port `2121`) to view console HDD and Fake USB saves by account or all accounts at once, with quick refresh and safe delete.
- **Send to Fake USB (`/data/fakeusb/PS4/APOLLO/`)** — Upload decrypted save folders, `.zip` archives, or multiple selected saves straight to Fake USB—complete with a preview card (thumbnail, Title ID, region, MB size) and side-by-side overwrite comparison.
- **Decrypt & Download via Payload** — Right-click an encrypted PS4 HDD save to push the built-in decryption payload to **GoldHEN BinLoader** (default port `9090`), see PS4 notifications as it dumps to `/data/decryptedSaves`, and transfer decrypted files back to your PC.
- **1-Click ZIP Backups & Sync Check** — Back up saves cleanly as `Game [TitleID] [Region] [Slot] [Date].zip` and compare PS4 saves against a PC backup folder (`BACKED UP`, `NEWER ON PS4`, `NEWER ON PC`, `NOT ON PC`).

### Experimental Tools
- **Convert Save Region** — Select a decrypted save and click **Convert Region** to swap its PS4 container (`PARAM.SFO`, `keystone`, `icon0.png`) using a dummy save from another region.
  > **Note:** Region conversion is experimental and does not work on every game (titles with custom internal checksums or extra save encryption may reject converted saves). Always keep backups of your originals.

---

## Supported Formats

| Source / Format | Details |
| :--- | :--- |
| **Decrypted Saves** | `sce_sys/param.sfo` + `icon0.png` (Apollo, Save Wizard, FTP dumps) |
| **Encrypted PS4 USB** | `PS4\SAVEDATA\<AccountID>\<CUSAxxxxx>\` (`savedata` + `.bin` sealed keys) |
| **Modded / Backup ZIPs** | Compressed save archives for quick inspection or Fake USB upload |
| **Standalone Metadata** | Individual `PARAM.SFO` and `pfsSKKey` `.bin` files |
| **Live Jailbroken PS4** | GoldHEN FTP (`2121`) and GoldHEN BinLoader (`9090`) over local network |

---

## Quick Start

### Requirements
- **Windows 10 / 11** (x64)
- **[.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)** *(required to run the app)*

### Running
1. Download the latest release from the [Releases](https://github.com/Krizpydonut/PS4-Save-Viewer/releases) page.
2. Extract (if downloaded as a `.zip`) and launch **`PS4SaveViewer.exe`**.
   > If using the multi-file package, keep `PS4SaveViewer.dll`, `PS4SaveViewer.Core.dll`, `PS4SaveViewer.deps.json`, and `PS4SaveViewer.runtimeconfig.json` in the same folder as `PS4SaveViewer.exe`.
3. Drop a save folder onto the window, click **Scan Drives**, or click **Connect PS4** and enter your PS4's LAN IP.

---

## Building from Source

Requires the **[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)**.

<details>
<summary>Show build, publish, and test commands</summary>

```powershell
# Build and run in Release mode
dotnet build PS4SaveViewer.App\PS4SaveViewer.App.csproj -c Release
dotnet run --project PS4SaveViewer.App\PS4SaveViewer.App.csproj -c Release

# Publish a standalone single-file executable
dotnet publish PS4SaveViewer.App\PS4SaveViewer.App.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=None -o publish\win-x64

# Run the test suite
dotnet run --project PS4SaveViewer.Tests\PS4SaveViewer.Tests.csproj -c Release
```

</details>

---

## Credits

- **[Apollo Save Tool (PS4)](https://github.com/bucanero/apollo-ps4)** by **bucanero** — Reference for PS4 save mounting/decryption behavior and Fake USB integration (`/data/fakeusb/PS4/APOLLO/`).

---

<div align="center">
  <sub>Released under the <a href="LICENSE">MIT License</a>. Always back up your PS4 saves before transferring, decrypting, or modifying files.</sub>
</div>
