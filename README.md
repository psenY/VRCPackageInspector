# VRCPackageInspector (v2.0.0)

**Zero-import streaming inspector, VRChat dependency analyzer, ProjectDiff checker, and selective `.meta`-preserving importer for Unity.**

[![Unity](https://img.shields.io/badge/Unity-2019.4+-black.svg?style=flat&logo=unity)](https://unity.com/)
[![VRChat](https://img.shields.io/badge/VRChat-Avatar%203.0-blue.svg?style=flat&logo=vrchat)](https://vrchat.com)
[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](LICENSE)
[![VPM Listing](https://img.shields.io/badge/VPM-Repository-2ea44f?style=flat&logo=github)](https://pseny.github.io/vpm-repository/)
[![Release](https://img.shields.io/github/v/release/psenY/VRCPackageInspector?color=orange&logo=github)](https://github.com/psenY/VRCPackageInspector/releases)

---

## Features (v2.0.0 Modular Rewrite)

- **Full Streaming TAR/GZip Engine (`Editor/Archives/`)**:
  - POSIX `ustar` (`prefix` + `name`), GNU LongName (`'L'`), GNU LongLink (`'K'`), PAX extended UTF-8 headers (`'x'` / `'g'`, byte-counted UTF-8 for CJK paths), GNU base-256 numeric fields, 512-byte padding, and two-zero-block EOF.
  - Handles `.unitypackage`, `.zip` (UTF-8 / Shift-JIS / default fallback), and nested `.unitypackage` entries.
  - Safe `.rar` / `.7z` inspection via whitelisted executables (`7z`, `7za`, `7zz`, `unrar` — never `cmd.exe`, `powershell.exe`, or `WinRAR.exe`), Win32 argument escaping, `--` option terminator, async stdout/stderr draining, timeouts, and cancel-triggered termination.
- **Defense-in-Depth Security (`Editor/Security/`)**:
  - Strict Zip Slip / `..` traversal / UNC / drive letter / NUL & control-char / Windows reserved device name (`CON`, `NUL`, `COM1-9`, `LPT1-9`) rejection.
  - Blocks TAR symlinks/hardlinks/devices/FIFOs and ZIP Unix symlink entries.
  - Configurable max entry size, max total uncompressed size, max entry count, max PAX header size, and compression-ratio archive-bomb guards.
- **Streaming Unity YAML & Texture/VRAM Parsers (`Editor/Parsers/`)**:
  - Single-pass line-streaming Unity YAML analyzer with verified script/DLL GUIDs and single-per-document fallbacks for **VRCPhysBone**, **VRCPhysBoneCollider**, **DynamicBone**, **DynamicBoneCollider**, **VRCFury** (including feature types), **Modular Avatar**, **AAO**, **VRCAvatarDescriptor**, **Materials/Shaders**, and texture references.
  - Header-only texture parser (zero full decode) for **PNG**, **JPEG**, **TGA**, **PSD/PSB**, **DDS**, and **EXR** with mip-aware RGBA32 & BC7/DXT5/DXT1 VRAM estimation honoring `.meta` `maxTextureSize` / `enableMipMap` / `textureCompression`.
  - Exact `.obj` vertex/triangle counting and `.fbx` metadata estimation.
- **ProjectDiff (`Editor/ProjectDiff/`)**:
  - Main-thread `AssetDatabase` snapshot + pure-C# diff classifying every entry as **New**, **Same**, **Overwrite**, **Moved**, or **GUID Conflict**, plus **Missing Shaders** and version hints.
- **Selective `.meta`-Preserving Importer (`Editor/Importer/`)**:
  - TreeView checkboxes with parent-child cascade; extracts checked assets directly into `Assets/` preserving original `.meta` GUIDs inside a batched `AssetDatabase.StartAssetEditing()` / `StopAssetEditing()` + `Refresh()` call, guarded by Zip Slip validation.
- **Reporting & Non-Blocking UI (`Editor/Export/`, `Editor/UI/`)**:
  - Export dependency-free **JSON** and **Markdown** inspection reports (UTF-8 without BOM).
  - Non-blocking background parsing with `CancellationToken`, generation guard, progress bar, pause/resume, search/category filters, and guaranteed `Texture2D` preview disposal on selection change, clear, domain reload, and window disable.

---

## Architecture

```text
Editor/
├── Models/       # PackageModels, AssetClassification, ProjectDiffModels
├── Security/     # ArchiveLimits, PathSecurityValidator, BoundedReadStream
├── Archives/     # PrefixedStream, TarStreamReader, UnityPackageReader, ZipArchiveReader, ExternalArchiveTool, ArchiveScanner
├── Parsers/      # UnityGuidDatabase, MetaFileParser, UnityYamlAnalyzer, TextureHeaderParser, TextureVramEstimator, MeshInfoEstimator
├── ProjectDiff/  # ProjectSnapshot, ProjectDiffEngine
├── Importer/     # SelectivePackageImporter
├── Export/       # ReportExporter (JSON & Markdown)
└── UI/           # PackageInspectorWindow, PackageTreeView, DashboardView, TexturePreviewController
Tests/
└── Editor/       # NUnit EditMode suite with real synthesized binary archives
```

---

## Installation

1. **VCC / ALCOM (Recommended)**: Add `https://pseny.github.io/vpm-repository/index.json` and install **VRC Package Inspector**.
2. **UPM Git URL**: Window → Package Manager → `+` → `Add package from git URL...` → `https://github.com/psenY/VRCPackageInspector.git`.
3. **Local**: Open `Package Manager` → `Add package from disk...` → select `package.json`.

---

## Usage

Open **Tools → VRC Package Inspector (v2.0)** in Unity, drag and drop `.unitypackage` / `.zip` / `.rar` / `.7z` files or folders into the drop area, and explore:
- **Prefabs** — per-prefab PhysBone, DynamicBone, VRCFury, Modular Avatar, AAO, SkinnedMesh, and Transform breakdown.
- **Overview & VRChat** — aggregated VRChat/NDMF component dashboard, VRAM estimates, asset type counts, and security rejections.
- **Files & Import** — filterable TreeView with texture preview, VRAM details, Diff badges, and checkbox selective `.meta`-preserving import.
- **Project Diff** — compares package GUIDs, paths, and shaders against the active Unity project.

---

## Related Tools

- [VRCPhysBoneMerger](https://github.com/psenY/VRCPhysBoneMerger)
- [VRCPackageInspector](https://github.com/psenY/VRCPackageInspector)
- [VRCFuryBlendShapeLinkHelper](https://github.com/psenY/VRCFuryBlendShapeLinkHelper)
- [VRCNDMenuManager](https://github.com/psenY/VRCNDMenuManager)
- [psenY7's VPM Listing](https://pseny.github.io/vpm-repository/)

---

## License

Licensed under the [GNU General Public License v3.0 (GPL-3.0)](LICENSE).
