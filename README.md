<p align="center">
  <img src="KaloZip.png" alt="KaloZip Logo" width="128" height="128" />
</p>

<h1 align="center">KaloZip</h1>

<p align="center">
  <strong>Modern, free, standalone archive manager for Windows — inspired by HaoZip, WinRAR and 7-Zip, with zero nags, zero ads, and no telemetry.</strong>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/version-0.3.7.1-CC0A0A" alt="Version 0.3.7.1" />
  <img src="https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-1f6feb" alt="Windows x64" />
  <img src="https://img.shields.io/badge/built%20with-.NET%208%20WPF-555555" alt=".NET 8 WPF" />
  <img src="https://img.shields.io/badge/mode-Standalone%20%26%20Portable-2ea043" alt="Standalone & Portable" />
</p>

<p align="center">
  Created by <strong>Nikos Georgousis</strong> — <a href="http://www.georgousis.info"><em>Hand Water Pump</em></a>
</p>

---

## Overview

**KaloZip** is a clean, standalone Windows desktop archive manager (`KaloZip.App.exe`) and command-line utility (`KaloZip.Cli.exe`) designed to combine the simplicity and friendliness of classic tools like **HaoZip** and **WinRAR** with a modern, ad-free .NET 8 WPF interface.

No external 7-Zip installation is required — KaloZip ships with a separate, replaceable LGPL-2.1+ 7-Zip engine inside `engine\`, so it works completely offline and portable right out of the folder. A full PDF User Guide is available in [`docs/KaloZip_User_Guide_v0.3.7.1.pdf`](docs/KaloZip_User_Guide_v0.3.7.1.pdf).

---

## Screenshots

| Home Screen (v0.3.8.1 — Light Theme) | Browse — Standard Toolbar (Light Theme) |
| :---: | :---: |
| ![Home screen](docs/images/home.png) | ![Standard toolbar](docs/images/browse_standard.png) |

| Browse — Double-Height Toolbar (Dark Theme) | Dark Theme — Tabbed Settings & Toolbar Customization |
| :---: | :---: |
| ![Double-height toolbar dark](docs/images/browse_large.png) | ![Dark theme Settings](docs/images/settings_dark.png) |

---

## Key Features (v0.3.7.1)

- **Multi-Format Archive Support (Built-In & Standalone):**
  - **Read, Browse, Test & Extract:** `ZIP`, `7Z`, `RAR` / `RAR5`, `TAR`, `GZIP` (`.gz`, `.tar.gz`, `.tgz`), `BZIP2` (`.bz2`, `.tar.bz2`, `.tbz2`), `XZ` (`.xz`, `.tar.xz`, `.txz`), `CAB`, `ISO` / `UDF`, `WIM` / `SWM` / `ESD`, `ARJ`, `LZH` / `LHA`, `CPIO`, `DEB`, `RPM`, `CHM`, `Z`, `DMG`, `VHD` / `VHDX`, and split volumes (`.001`).
  - **Create:** `ZIP`, `7Z` (LZMA2, solid blocks, dictionary, threads, **AES-256 + header encryption**), `TAR`, `GZIP` (`.gz` / `.tar.gz`), `BZIP2` (`.bz2` / `.tar.bz2`), `XZ`, AES-256 encrypted `ZIP`, and split multi-volume archives (`-v`).
  - **Edit Existing ZIP Archives:** Add/update files directly into any subfolder, rename (`F2`), delete entries, and read/write archive comments with atomic temp-file replacement.
- **Full Two-Way Drag & Drop:**
  - **Details List:** Drag files/folders *in* to add to an open unencrypted ZIP (or open a dropped archive, or start a new archive in folder mode) with a visual drop overlay cue; drag selected rows *out* to Windows Explorer / Desktop to extract.
  - **`FOLDERS` Tree Pane:** Drag files/folders straight onto a specific folder node (e.g. `docs/`) to add inside it; drag a folder node (or root archive node) *out* to extract it.
- **Customizable HaoZip / WinRAR Style Toolbar:**
  - Toggle live between **standard (~50 px)** and **double-height (~96 px stacked icon)** toolbar buttons from either the top-right resize button or **Settings**.
  - Hide or show any of the 9 main toolbar buttons (`Add`, `Extract`, `Extract to…`, `Test`, `View`, `Rename`, `Delete`, `Info`, `Comment`) in **Settings → Toolbar** to declutter the bar.
  - Measured-width dynamic label collapsing automatically switches `About` → `Settings` → `Comment` to icon-only only when the window gets too narrow — zero overlap.
- **6 Built-In Quick Tools (Home Screen + Context Menu):**
  - **Checksum:** Streaming `CRC-32`, `MD5`, `SHA-1`, and `SHA-256` digests with one-click copy.
  - **Benchmark:** Runs the bundled LZMA compression/decompression benchmark with live stop & copy.
  - **Convert Archive:** Converts any readable archive into `ZIP`, `7Z`, `TAR`, `.tar.gz`, or `.tar.bz2`.
  - **Batch Rename:** Prefix, suffix, find/replace, and sequential numbering with a live before → after preview.
  - **Repair Archive:** Recovers readable files from a damaged archive and rebuilds a clean copy without touching the original.
  - **SFX Maker:** Combines a `.7z` archive with bundled `engine\7z.sfx` or `engine\7zCon.sfx` into a standalone self-extracting `.exe` (also available via right-click **`Create SFX…`** inside Browse).
- **Opt-In Windows Explorer Integration (No Admin Required):**
  - Per-user (`HKCU`) context menu entries scoped strictly to archive extensions: **`Open with KaloZip`** and **`Extract to… (KaloZip)`**.
  - Optional per-user archive file associations.
  - Double-clicking an archive opens directly into the Browse view with **zero Home screen flash**.
- **Themes, Dialogs & Desktop Polish:**
  - **Light / Dark / Follow Windows** themes with a warm-neutral palette and KaloZip red accent sampled from the logo.
  - **Extract dialog** includes a **`Create a folder named '<archive>'`** checkbox, overwrite policies (`Ask`, `Overwrite`, `Skip`, `Keep both`), path toggle, and password input.
  - Redesigned **3-tab Settings window** (zero scrollbar) accessible from both **Home** and **Browse**, plus a styled modal **About** dialog.

---

## Supported Formats & Capabilities

| Format | Open / List | Extract | Test | Create | Edit / Update |
| :--- | :---: | :---: | :---: | :---: | :---: |
| **ZIP** (`.zip`, `.zipx`, `.jar`) | ✓ | ✓ (ZipCrypto & AES-256) | ✓ | ✓ (AES-256 optional) | ✓ (Add, Rename, Delete, Comment) |
| **7Z** (`.7z`) | ✓ | ✓ (Solid & AES-256) | ✓ | ✓ (Solid, Header Enc.) | — |
| **TAR** (`.tar`) | ✓ | ✓ | ✓ | ✓ | — |
| **GZIP** (`.gz`, `.tar.gz`, `.tgz`) | ✓ | ✓ | ✓ | ✓ | — |
| **BZIP2** (`.bz2`, `.tar.bz2`, `.tbz2`) | ✓ | ✓ | ✓ | ✓ | — |
| **XZ** (`.xz`, `.tar.xz`, `.txz`) | ✓ | ✓ | ✓ | ✓ | — |
| **Split Volumes** (`.001`) | ✓ | ✓ | ✓ | ✓ (`-v`) | — |
| **RAR / RAR5** (`.rar`) | ✓ | ✓ | ✓ | — | — |
| **CAB, ISO, UDF, WIM, ARJ, LZH, CPIO, DEB, RPM, CHM, Z, DMG, VHD** | ✓ | ✓ | ✓ | — | — |

---

## Command-Line Interface (`KaloZip.Cli.exe`)

```text
kalozip a backup.tar.gz C:\Users\me\Documents      # Create archive (zip, tar, gz, bz2)
kalozip u backup.zip notes.txt                     # Add/update files inside existing ZIP
kalozip d backup.zip old.txt                       # Delete entries from existing ZIP
kalozip l archive.7z                               # List contents
kalozip t backup.zip                               # Test integrity
kalozip x archive.7z -o D:\Restore -aoa            # Extract (-aoa overwrite, -aos skip, -aou rename)
```

---

## Project Structure

```text
HaozipClone/
├── README.md
├── KaloZip.png                         # Brand icon & logo artwork
├── KaloZip.slnx                        # .NET 8 solution
├── Directory.Build.props               # Single source of truth for version (x.x.x.x)
├── THIRD_PARTY_NOTICES.txt             # MIT & LGPL-2.1+ attribution
├── docs/
│   └── KaloZip_User_Guide_v0.3.7.1.pdf # Complete illustrated User Guide
├── engine/                             # Bundled replaceable 7-Zip 26.06 engine (LGPL-2.1+)
│   ├── 7z.exe
│   ├── 7z.dll
│   ├── 7z.sfx
│   ├── 7zCon.sfx
│   └── 7-Zip-License.txt
├── scripts/
│   └── package-portable.ps1            # Builds standalone portable release in dist\
├── src/
│   ├── KaloZip.Core/                   # Core archive service, providers, models, CRC-32
│   ├── KaloZip.App/                    # .NET 8 WPF desktop application (MVVM)
│   └── KaloZip.Cli/                    # Console front end
└── tests/
    └── KaloZip.Tests/                  # 31 xUnit tests incl. real 7-Zip interop
```

---

## Build & Package

```powershell
# Build Release (0 warnings, 0 errors)
dotnet build KaloZip.slnx -c Release

# Run all tests (31/31)
dotnet test tests\KaloZip.Tests\KaloZip.Tests.csproj -c Release --no-build

# Stage standalone portable release into dist\
pwsh -File scripts\package-portable.ps1
```

---

## User Guide

A complete, illustrated PDF guide covering every screen, toolbar button, menu item, Quick Tool, keyboard shortcut, drag-and-drop workflow, and CLI command (valid for **v0.3.7.1**) is located at:

- [`docs/KaloZip_User_Guide_v0.3.7.1.pdf`](docs/KaloZip_User_Guide_v0.3.7.1.pdf)

---

## License & Attribution

KaloZip is developed by **Nikos Georgousis** — [*Hand Water Pump*](http://www.georgousis.info).  
Repository: [https://github.com/limbo666/KaloZip](https://github.com/limbo666/KaloZip)

Third-party components (see [`THIRD_PARTY_NOTICES.txt`](THIRD_PARTY_NOTICES.txt)):
- **SharpCompress 1.0.0** — MIT License
- **7-Zip 26.06 Engine** (`engine\7z.exe`, `engine\7z.dll`, `7z.sfx`, `7zCon.sfx`) — GNU LGPL-2.1+ with the unRAR restriction (full text in `engine\7-Zip-License.txt`)
- **UI Icons** — Segoe Fluent Icons / Segoe MDL2 Assets (provided by Windows; not redistributed)
