<div align="center">

<h1>
  <img src="PS4SaveViewer.App/Assets/app_icon.png" alt="PS4 Save Viewer Icon" width="56" align="absmiddle" />
  &nbsp;PS4 Save Viewer
</h1>

A Windows desktop viewer for PlayStation 4 save files — supporting both **encrypted USB saves** (`PS4\SAVEDATA\<AccountID>\<TitleID>\...`) and **decrypted saves** (`sce_sys\param.sfo`, `icon0.png`), with automatic Windows Light/Dark mode support.

</div>

## Features

- **Drag & Drop + Folder / Drive Scanning**: Drop a `PS4`, `SAVEDATA`, Account ID, Title ID, save slot folder, `param.sfo`, or `.bin` sealed key anywhere on the window — or click **Scan Drives** to auto-detect `\PS4\SAVEDATA` on connected drives.
- **Game & Title ID Inspection**:
  - Reads `TITLE_ID`, `MAINTITLE`, `SUBTITLE`, `DETAIL`, `SAVEDATA_DIRECTORY`, `SAVEDATA_BLOCKS` (allocated MB), `SAVEDATA_LIST_PARAM`, and `ACCOUNT_ID` directly from `PARAM.SFO` on decrypted saves.
  - Extracts Title ID, Account ID, save container size, timestamps, and `pfsSKKey` sealed key fields (`Magic`, `Version/Flags`, `IV`, `Encrypted Key`, `HMAC/SHA-256 Digest`) from encrypted PS4 USB saves.
- **Region Identification**:
  - Maps Title ID prefixes (`PLJM`/`PCJS` = Japan, `PLAS`/`PCAS` = Asia, `PCKS`/`PLKS` = Korea, `PCCS`/`PLCS` = China, `CUSP` = Europe, `CUSA` = multi-region SKU resolved via Content ID / database).
  - Resolves PSN Content ID prefixes (`UP` = US / R1, `EP` = EU / R2, `JP` = JP / R2, `HP` = AS / R3, `KP` = KR / R3, `CP` = CN).
- **Title Lookup & Caching**:
  - Built-in offline title database + local JSON & icon cache (`%LocalAppData%\PS4SaveViewer`).
  - Optional **Auto Online Lookup** (`•••` menu) queries PlayStation Update XML (`-ver.xml`), PlayStation `tmdb2` (for official game names & icons), and SerialStation API as fallback.
- **Appearance & Export**:
  - Follows Windows Light/Dark mode automatically or can be switched via **`•••` → `Appearance`** (`Light mode`, `Dark mode`, `System`).
  - Inspect save files with a 512-byte hex + ASCII previewer and export reports to **JSON** or **CSV**.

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
