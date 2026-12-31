<p align="center">
  <img src="KaloZip.png" alt="KaloZip Logo" width="128" height="128" />
</p>

<h1 align="center">KaloZip</h1>

<p align="center">
  <strong>Modern, free, standalone archive manager for Windows — inspired by HaoZip, WinRAR and 7-Zip, with zero nags, zero ads, and no telemetry.</strong>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/version-0.4.9.2-CC0A0A" alt="Version 0.4.9.2" />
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

No external 7-Zip installation is required — KaloZip ships with a separate, replaceable LGPL-2.1+ 7-Zip engine inside `engine\`, so it works completely offline and portable right out of the folder. A full PDF User Guide is available in [`docs/KaloZip_User_Guide_v0.4.9.0.pdf`](docs/KaloZip_User_Guide_v0.4.9.0.pdf).

---

## Screenshots

| Home Screen (Light Theme) | Browse — Standard Toolbar (Light Theme) |
| :---: | :---: |
| ![Home screen](docs/images/home.png) | ![Standard toolbar](docs/images/browse_standard.png) |

| Browse — Double-Height Toolbar (Dark Theme) | Dark Theme — Tabbed Settings & Toolbar Customization |
| :---: | :---: |
| ![Double-height toolbar dark](docs/images/browse_large.png) | ![Dark theme Settings](docs/images/settings_dark.png) |

---

## Key Features (v0.4.9.2)

- **Multi-Format Archive Support (Built-In & Standalone):**
  - **Read, Browse, Test & Extract:** `ZIP`, `7Z`, `RAR` / `RAR5`, `TAR`, `GZIP` (`.gz`, `.tar.gz`, `.tgz`), `BZIP2` (`.bz2`, `.tar.bz2`, `.tbz2`), `XZ` (`.xz`, `.tar.xz`, `.txz`), `CAB`, `ISO` / `UDF`, `WIM` / `SWM` / `ESD`, `ARJ`, `LZH` / `LHA`, `CPIO`, `DEB`, `RPM`, `CHM`, `Z`, `DMG`, `VHD` / `VHDX`, and split volumes (`.001`).
  - **Create:** `ZIP`, `7Z` (LZMA2, solid blocks, dictionary, threads, **AES-256 + header encryption**), `TAR`, `GZIP` (`.gz` / `.tar.gz`), `BZIP2` (`.bz2` / `.tar.bz2`), `XZ`, AES-256 encrypted `ZIP`, and split multi-volume archives (`-v`).
  - **Edit Existing Archives:** Add/update, rename (`F2`), delete entries, and read/write comments in **ZIP**; **add & delete** entries inside existing **7Z** archives.
  - **Safe Create Options:** Optional **Test archive after creating**, **Delete source files after archiving (Recycle Bin)** (sources are deleted *only* after integrity verification passes), **Default format** selector (`ZIP`, `7Z`, `TAR`, `GZIP`, `BZIP2`), and one-step **Create SFX archive (self-extracting .exe)** right inside **Add to Archive** (when `7Z` is selected).
- **Full Two-Way Drag & Drop & Recursive Search:**
  - **Details List & `FOLDERS` Tree Pane:** Drag files/folders *in* to add directly into the target folder for unencrypted `ZIP` and **`7Z`** archives (or open a dropped archive / create a new one); drag items or folder nodes *out* to Windows Explorer / Desktop to extract cleanly (**flat single-file drag-out** without internal archive folders, and protected against accidental self-drop).
  - **Recursive Archive Search:** Typing in the search bar inside an archive finds matching names and paths across **all nested subfolders**.
- **Customizable HaoZip / WinRAR Style Toolbar:**
  - Toggle live between **standard** and **double-height stacked icon** toolbar buttons from either the top-right resize button or **Settings**.
  - Hide or show any of the 10 action buttons (`Add`, `Extract`, `Extract to…`, `Test`, `View`, `Rename`, `Delete`, `Info`, `Comment`, `Tools`) in **Settings → Toolbar**.
  - Measured-width dynamic label collapsing prevents overlap on narrow windows.
- **7 Built-In Quick Tools (Home Screen + `Tools` Window):**
  - **Protect with password:** Re-packs `.zip` / `.7z` archives with **AES-256 encryption** (plus header encryption for `.7z`).
  - **Checksum:** Streaming `CRC-32`, `MD5`, `SHA-1`, and `SHA-256` digests with one-click copy.
  - **Benchmark:** Runs the bundled LZMA compression/decompression benchmark with live stop & copy.
  - **Convert Archive:** Converts any readable archive into `ZIP`, `7Z`, `TAR`, `.tar.gz`, or `.tar.bz2`.
  - **Batch Rename:** Prefix, suffix, find/replace, and sequential numbering with a live before → after preview.
  - **Repair Archive:** Recovers readable files from a damaged archive and rebuilds a clean copy without touching the original.
  - **SFX Maker:** Combines a `.7z` archive with bundled `engine\7z.sfx` or `engine\7zCon.sfx` into a standalone self-extracting `.exe` (also available via right-click **`Create SFX…`**).
- **Opt-In, Self-Healing Windows Explorer Integration (No Admin Required):**
  - **Individual toggles** in **Settings → Windows** let you enable or disable every Explorer item separately (*Open with KaloZip*, *Extract here*, *Extract to…*, *Add to archive…*, *Add to ZIP (instant)*, and *Right-drag extract menu*) plus file associations.
  - **Multi-select batching** merges multiple selected Explorer items into one archive created right inside the selected files' folder (matches WinRAR / 7-Zip).
  - **Silent background actions:** Right-click *Add to ZIP (instant)* runs headless by default (optional toggle to open afterward), cancelling *Add to archive…* exits silently, and *Mute success messages* hides creation/SFX confirmation popups.
  - **Versioned DLL staging:** `KaloZipShellExt.dll` is automatically staged to `%LocalAppData%\KaloZip\shellext\<version>\` so Windows Explorer never locks your portable folder, USB drive, or installation directory.
  - **Customizable Archive File Icons:** Choose from **7 embedded multi-resolution archive icons** (*Berry* default, *Red*, *Graphite*, *Azure*, *Sage*, *Taupe*, *Cobalt*) while keeping the KaloZip program icon separate.
  - Double-clicking an archive opens directly into the Browse view with **zero Home screen flash**.
- **Themes, Dialogs & Desktop Polish:**
  - **7 Color Schemes:** `Light — Classic Crimson`, `Light — Cool Slate`, `Light — Warm Paper`, `Dark — Charcoal Crimson`, `Dark — Midnight Navy`, `Dark — Graphite Emerald`, and `System — Follow Windows` with global theme-aware controls.
  - **Extract dialog** includes **`Create a folder named '<archive>'`**, overwrite policies (`Ask`, `Overwrite`, `Skip`, `Keep both`), path toggle, and password input.
  - Redesigned **4-tab Settings window** (*Appearance*, *Toolbar*, *General*, *Windows* — zero scrollbar) accessible from both **Home** and **Browse**, plus a styled modal **About** dialog with an on-demand, zero-telemetry **Check updates** button and a built-in **Diagnostics** tab.
  - **Smart Diagnostics (`About → Diagnostics`):** Inspects the **Program folder check** (running folder vs. what Windows Explorer expects, with match/mismatch confirmation), bundled libraries, 7-Zip engine version match, SFX stubs, license text, right-drag DLL (`KaloZipShellExt.dll` + `AppExePath`), individual Explorer context menu readiness, cached archive icon, `settings.json`, and local help PDF — with `OK` / `WARN` / `ISSUE` badges, actionable **Fix:** hints, **Copy report**, and a one-click **Fix registration** button when issues are detected.
  - **Theme-Aware Dialogs, Safe Clipboard & Rolling Session Log:** Custom `MessageDialogWindow` replaces every native Windows `MessageBox` across all 7 color schemes; retry-safe `ClipboardHelper` prevents `CLIPBRD_E_CANT_OPEN` crashes; optional auto-rotating session log (`%LocalAppData%\KaloZip\logs\`, max 3 files × 512 KB) adds an **Open log** button right on extraction errors.

---

## Supported Formats & Capabilities

| Format | Open / List | Extract | Test | Create | Edit / Update |
| :--- | :---: | :---: | :---: | :---: | :---: |
| **ZIP** (`.zip`, `.zipx`, `.jar`) | ✓ | ✓ (ZipCrypto & AES-256) | ✓ | ✓ (AES-256 optional) | ✓ (Add, Rename, Delete, Comment) |
| **7Z** (`.7z`) | ✓ | ✓ (Solid & AES-256) | ✓ | ✓ (Solid, Header Enc.) | ✓ (Add & Delete) |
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
│   └── KaloZip_User_Guide_v0.4.9.0.pdf # Complete illustrated User Guide
├── engine/                             # Bundled replaceable 7-Zip 26.06 engine (LGPL-2.1+)
│   ├── 7z.exe
│   ├── 7z.dll
│   ├── 7z.sfx
│   ├── 7zCon.sfx
│   └── 7-Zip-License.txt
├── scripts/
│   ├── package-portable.ps1            # Builds standalone portable release in dist\
│   ├── KaloZip.iss                     # Inno Setup 6 per-user installer script
│   ├── build-installer.ps1             # Builds portable folder, .zip & Setup .exe
│   └── publish-release.ps1             # Builds SFX, verifies SHA-256 & publishes GitHub release
├── src/
│   ├── KaloZip.Core/                   # Core archive service, providers, models, CRC-32
│   ├── KaloZip.App/                    # .NET 8 WPF desktop application (MVVM)
│   └── KaloZip.Cli/                    # Console front end
└── tests/
    └── KaloZip.Tests/                  # 34 xUnit tests incl. real 7-Zip interop
```




---

## User Guide

A complete, illustrated PDF guide covering every screen, toolbar button, menu item, Quick Tool, keyboard shortcut, drag-and-drop workflow, and CLI command (valid for **v0.4.9.0**) is located at:

- [`docs/KaloZip_User_Guide_v0.4.9.0.pdf`](docs/KaloZip_User_Guide_v0.4.9.0.pdf)

---

## License & Attribution

KaloZip is developed by **Nikos Georgousis** — [*Hand Water Pump*](http://www.georgousis.info).  
Repository: [https://github.com/limbo666/KaloZip](https://github.com/limbo666/KaloZip)

Third-party components (see [`THIRD_PARTY_NOTICES.txt`](THIRD_PARTY_NOTICES.txt)):
- **SharpCompress 1.0.0** — MIT License
- **7-Zip 26.06 Engine** (`engine\7z.exe`, `engine\7z.dll`, `7z.sfx`, `7zCon.sfx`) — GNU LGPL-2.1+ with the unRAR restriction (full text in `engine\7-Zip-License.txt`)
- **UI Icons** — Segoe Fluent Icons / Segoe MDL2 Assets (provided by Windows; not redistributed)
