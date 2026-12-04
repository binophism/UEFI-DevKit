# UEFI Dev Kit

**A complete UEFI / EDK II (TianoCore) development experience inside Visual Studio.**

![Visual Studio](https://img.shields.io/badge/Visual%20Studio-2022%20%7C%202026-5C2D91?logo=visualstudio&logoColor=white)
![.NET Framework](https://img.shields.io/badge/.NET%20Framework-4.7.2-512BD4?logo=dotnet)
![Platform](https://img.shields.io/badge/platform-Windows-0078D6?logo=windows&logoColor=white)
![Status](https://img.shields.io/badge/status-active-brightgreen)

UEFI Dev Kit turns Visual Studio into a firmware development environment: it highlights EDK II file
formats with code folding and Quick Info tooltips, drives full-platform and single-module EDK II builds
with Error List diagnostics, boots applications and drivers in QEMU with OVMF (including live serial
console capture and GDB stub support), and generates/converts EFI GUIDs — without leaving the IDE.

Developed by **MohammadMahdi Anbaraki**.

---

## Table of contents

- [Features](#features)
- [Requirements](#requirements)
- [Installation](#installation)
- [Quick start](#quick-start)
- [Keyboard shortcuts](#keyboard-shortcuts)
- [Settings reference](#settings-reference)
- [Repository layout](#repository-layout)
- [Building and testing from source](#building-and-testing-from-source)
- [Troubleshooting](#troubleshooting)
- [Author](#author)

---

## Features

### Dedicated UEFI menu, toolbar & context menus

Everything is reachable from **Extensions → UEFI Development**, the optional **UEFI Development**
toolbar (**View → Toolbars**), the **UEFI Dev Kit** editor context submenu, and Solution Explorer
right-click actions on `.dsc` files:

| Command | What it does |
| --- | --- |
| **UEFI Tools & Explorer** | Opens the dockable tool window (also under **Tools**) |
| **Build Active UEFI Target (DSC)** | Builds the active `.dsc` platform with `build.exe` |
| **Build Active Module (INF)** | Builds only the active `.inf` module (`build -m ...`) |
| **Rebuild Active UEFI Target** | Cleans and rebuilds from scratch |
| **Clean UEFI Target Build Artifacts** | Removes previous build output |
| **Cancel Active UEFI Build** | Terminates the running build process tree |
| **Run in QEMU (OVMF)** | Boots the built firmware, application, or driver in QEMU |
| **Run in QEMU (Wait for GDB)** | Launches QEMU paused with GDB server on `tcp::1234` (`-s -S`) |
| **Stop Running QEMU** | Stops the currently running QEMU instance |
| **Open Referenced EDK II File** | Resolves and opens `.inf`, `.dec`, `.dsc`, `!include`, or `#include` under caret |
| **EFI GUID Generator...** | Opens the GUID Lab tab to generate or convert EFI GUIDs |
| **Insert EFI GUID at Caret** | Inserts a context-appropriate GUID (C struct in `.c`/`.h`, UUID in `.inf`/`.dsc`) |
| **Set as Active UEFI Platform (DSC)** | Sets a selected `.dsc` file in Solution Explorer as the active target |
| **Open UEFI Developer Shell** | Opens a command prompt with `WORKSPACE`, `NASM_PREFIX`, `IASL_PREFIX`, and `edksetup.bat` applied |
| **UEFI Development Settings...** | Jumps straight to the extension's options page |

### UEFI Tools & Explorer window

A dockable WPF panel organized into three tabs:

- **Build & Run** — EDK II root setup, auto-detection, architecture-aware IntelliSense header/define
  patching, Build / Module / Rebuild / Clean / Cancel actions, QEMU Run / GDB / Stop controls, and
  live environment diagnostics for **Workspace**, **Toolchain**, **NASM**, **IASL**, **Python 3**,
  **QEMU**, and **Firmware**.
- **EDK II Explorer** — parses the active `.dsc` (and recursive `!include` files), displays platform
  metadata, filters `!include` and `[Components]` `.inf` modules, opens files in the editor, and builds
  individual `.inf` modules in one click.
- **GUID Lab** — generates new GUIDs or parses/converts pasted UUID and C-struct GUIDs into C
  `EFI_GUID` struct, C global (`GLOBAL_REMOVE_IF_UNREFERENCED`), C header (`#define` + `extern`),
  DEC declaration, and Registry UUID formats.

### Editor intelligence for EDK II files

Built on Visual Studio MEF editor services for `.inf`, `.dec`, `.dsc`, `.fdf`, `.uni`, `.vfr`, `.hfr`,
`.asl`, and `.dsl`:

- **Syntax highlighting** — content-type-aware highlighting for `[Section]` headers, `!include` /
  `#string` / `#language` directives, `$(MACRO)` variables, PCD references, GUIDs, strings, hex/decimal
  numbers, line comments, and multiline `/* ... */` block comments.
- **Code folding / outlining** — collapsible `[Section]` regions in `.inf`/`.dec`/`.dsc`/`.fdf` and
  `{ ... }` blocks in `.asl`/`.dsl`/`.vfr`/`.hfr`.
- **Quick Info hover tooltips** — inspect any GUID (shows UUID + C struct), read EDK II section and
  keyword specification docs, or preview resolved paths for `!include`, `.inf`, and `.dec` references.

### Output panes & Error List

- **UEFI Development** pane streams `build.exe` and `edksetup.bat` output live with optional timestamps.
- **UEFI QEMU Serial** pane captures guest serial/debug output (`-serial stdio`) directly inside VS.
- **Error List** integration parses MSVC, EDK II `build.py`, NASM, and IASL errors and warnings into
  clickable Visual Studio Error List entries.

### Code snippets (C / C++)

Automatically registered for Visual Studio C/C++ via pkgdef:

| Shortcut | Content |
| --- | --- |
| `uefiapp` | Full UEFI application skeleton (`UefiMain`) |
| `uefidxe` | Full DXE driver skeleton (`DriverEntryPoint`) |
| `uefipeim` | PEI Module (`PEIM`) entry point skeleton |
| `uefiprotocol` | `gBS->LocateProtocol` with error check |
| `uefiinstall` | `gBS->InstallMultipleProtocolInterfaces` pattern |
| `uefipool` | `AllocateZeroPool` + `FreePool` safe cleanup |
| `uefihandle` | `gBS->LocateHandleBuffer` enumeration loop |
| `uefivar` | `gRT->GetVariable` pattern |
| `uefievent` | `gBS->CreateEvent` + `SetTimer` pattern |
| `uefiguid` | `GLOBAL_REMOVE_IF_UNREFERENCED EFI_GUID` definition |

*(Also includes `Snippets\uefi_inf.snippet` for reference, plus dedicated Item Templates below.)*

### Project & item templates

**New Project templates (`File → New → Project`):**
- **UEFI Application (EDK II)**
- **UEFI DXE Driver (EDK II)**
- **UEFI Runtime Driver (EDK II)** (`ExitBootServices` & `SetVirtualAddressMap`)
- **UEFI Library (EDK II)** (`LIBRARY_CLASS` header + implementation)

**New Item templates (`Project → Add New Item`):**
- EDK II Module (`.inf`), Package Declaration (`.dec`), Platform Description (`.dsc`), Flash Description (`.fdf`), UEFI VFR Form (`.vfr`), HII Unicode Strings (`.uni`), and ACPI ASL Table (`.asl`).

---

## Requirements

| Component | Notes |
| --- | --- |
| **Visual Studio 2022 (17.x) or 2026 (18.x)** | Community, Professional, or Enterprise, amd64 |
| **.NET Framework 4.7.2** | Required by the VSIX |
| **EDK II workspace** | A checkout of [edk2](https://github.com/tianocore/edk2) containing `edksetup.bat` |
| **NASM** | **Required** — `nasm.exe` on `PATH` or `%LOCALAPPDATA%\bin\NASM\` |
| **IASL** | **Required** — `iasl.exe` on `PATH` or `%LOCALAPPDATA%\bin\IASL\` |
| **Python 3** | **Required** — runs the EDK II BaseTools (`build.exe`) |
| **C++ toolchain** | **Required** — *Desktop development with C++* workload |
| **QEMU** *(optional)* | `qemu-system-x86_64.exe` (or arch equivalent) for running images |
| **OVMF / UEFI firmware** *(optional)* | `OVMF.fd`, `OVMF_CODE.fd`, `QEMU_EFI.fd`, etc. |

---

## Installation

### From a built VSIX

1. Close Visual Studio.
2. Double-click `UefiDevExtension.vsix` (produced under
   `build\bin\Release\net472\UefiDevExtension.vsix`, or `build\ninja\dist\Release\UefiDevKit-*.vsix` via CMake).
3. Click **Install** in the VSIX Installer window.
4. Start Visual Studio — **Extensions → UEFI Development** appears in the menu bar.

---

## Quick start

1. Open **Tools → Options → UEFI Development → General** and set **EDK II Workspace Root** to the
   folder containing `edksetup.bat` (for example `D:\edk2`).
2. Open **Extensions → UEFI Development → UEFI Tools & Explorer** and click **Auto-detect** then
   **Apply & fix headers** to sync `WORKSPACE` and IntelliSense.
3. Set the **Active platform (DSC)** file (for example `OvmfPkg/OvmfPkgX64.dsc`) and pick your
   architecture and target.
4. Press **Build** (`Ctrl+Alt+B`) or **Build Active Module (INF)** (`Ctrl+Alt+M`).
5. Press **Run in QEMU** (`Ctrl+Alt+Q`) to boot the result.

---

## Keyboard shortcuts

| Shortcut | Command |
| --- | --- |
| `Ctrl+Alt+B` | Build Active UEFI Target (DSC) |
| `Ctrl+Alt+M` | Build Active Module (INF) |
| `Ctrl+Alt+Q` | Run in QEMU (OVMF) |
| `Ctrl+Alt+G` | EFI GUID Generator |
| `Ctrl+Alt+O` | Open Referenced EDK II File |

---

## Settings reference

**Tools → Options → UEFI Development → General**

### EDK II Build Settings

| Setting | Description | Default |
| --- | --- | --- |
| EDK II Workspace Root | Path to the workspace containing `edksetup.bat` | `D:\edk2` |
| Packages Path (`PACKAGES_PATH`) | Extra package search paths, separated by semicolons | *empty* |
| Active DSC Platform File | Path to the active `.dsc` platform description | `OvmfPkg/OvmfPkgX64.dsc` |
| Target Architecture | `X64`, `IA32`, `ARM`, `AARCH64`, `RISCV64` | `X64` |
| Tool Chain Tag | Toolchain identifier from `Conf/tools_def.txt`; empty auto-detects | *empty* |
| Build Target | `DEBUG`, `RELEASE`, `NOOPT` | `DEBUG` |
| Parallel Threads | Concurrent build threads (`build -n`) | `4` |

### QEMU & OVMF Emulation

| Setting | Description | Default |
| --- | --- | --- |
| QEMU Executable Path | QEMU executable path, or auto-detected for the selected architecture | `qemu-system-x86_64` |
| OVMF Firmware File | Path to firmware `.fd` (`OVMF.fd`, `OVMF_CODE.fd`, `QEMU_EFI.fd`) | *empty* |
| Virtual Machine Memory | Guest memory size (`512M`, `1G`, …) | `512M` |
| Boot Mode | `Auto` (run app / load driver) or `ShellOnly` | `Auto` |
| Virtual FAT Shared Directory | Directory mounted as `fs0:` in the UEFI Shell | *empty* |
| Capture Serial Console | Stream QEMU `-serial stdio` output to the `UEFI QEMU Serial` pane | `true` |
| Use Writable OVMF_VARS NVRAM | Attach a writable copy of `OVMF_VARS.fd` when using `OVMF_CODE.fd` | `true` |
| Additional QEMU Arguments | Extra command-line arguments for QEMU | `-net none` |

### Output & Diagnostics

| Setting | Description | Default |
| --- | --- | --- |
| Clear Output Before Build | Clear the pane before each build | `true` |
| Show Timestamp | Prefix output lines with a timestamp | `true` |
| Populate Error List | Parse MSVC, EDK II, NASM, and IASL diagnostics into the Error List | `true` |

---

## Repository layout

```
UEFI-DevKit/
├── UefiDevKit.slnx                         # Solution (extension + unit tests)
├── .github/workflows/ci.yml                # GitHub Actions build & test workflow
├── README.md
├── src/
│   └── UefiDevExtension/
│       ├── UefiDevExtension.csproj         # SDK-style VSIX project
│       ├── source.extension.vsixmanifest   # VSIX manifest
│       ├── UefiPackage.cs                  # AsyncPackage entry point
│       ├── ProvideUefiSnippetsAttribute.cs # Registers C/C++ snippets in pkgdef
│       ├── UefiPackage.vsct                # Menus, toolbar, context menus, keybindings
│       ├── Classifier/                     # EDK II syntax highlighting (MEF)
│       ├── Editor/                         # Outlining/folding & Quick Info hover docs
│       ├── Commands/                       # Menu & editor context command handlers
│       ├── Options/                        # Tools → Options page
│       ├── Services/                       # Build, diagnostics, parser, IntelliSense, QEMU, GUID
│       ├── ToolWindows/                    # UEFI Tools & Explorer (WPF)
│       ├── ProjectTemplates/               # App, DXE Driver, Runtime Driver, Library templates
│       ├── ItemTemplates/                  # .inf, .dec, .dsc, .fdf, .vfr, .uni, .asl templates
│       ├── Snippets/                       # C/C++ UEFI code snippets
│       └── Resources/                      # Icons and images
└── tests/
    └── UefiDevExtension.Tests/             # MSTest unit test suite
```

---

## Building and testing from source

Using CMake presets (same flow as CI):

```powershell
cmake --preset default
cmake --build --preset release
ctest --preset release
```

Or using Visual Studio's MSBuild and VSTest directly:

```powershell
& "C:\Program Files\Microsoft Visual Studio\18\Enterprise\MSBuild\Current\Bin\MSBuild.exe" `
    "UefiDevKit.slnx" /restore /p:Configuration=Release /v:minimal

& "C:\Program Files\Microsoft Visual Studio\18\Enterprise\Common7\IDE\Extensions\TestPlatform\vstest.console.exe" `
    "tests\UefiDevExtension.Tests\bin\Release\net472\UefiDevExtension.Tests.dll"
```

The VSIX is produced at `build\bin\Release\net472\UefiDevExtension.vsix` (and copied to
`build\ninja\dist\Release\UefiDevKit-*.vsix` when built with CMake).

---

## Troubleshooting

**The UEFI menu does not appear**
Confirm the extension is installed under **Extensions → Manage Extensions → Installed**, then restart Visual Studio.

**`Error: Workspace path '…' does not exist`**
Set a valid **EDK II Workspace Root** containing `edksetup.bat`, or click **Auto-detect** in the tool window.

**`Could not detect a supported Visual Studio installation`**
Set the **Tool Chain Tag** manually (for example `VS2022` or `VS2026`) so it matches an entry in `Conf/tools_def.txt`.

**QEMU does not start / No firmware found**
Check the **Environment diagnostics** card in the tool window, or use **Auto-detect QEMU and OVMF** in Settings.

**IntelliSense cannot find UEFI headers**
Open **UEFI Tools & Explorer** and click **Apply & fix headers** after setting your workspace and target architecture.

---

## Author

**MohammadMahdi Anbaraki**

**Amir Mohammad Jahangirzad**


- Repository: [github.com/binophism/UEFI-DevKit](https://github.com/binophism/UEFI-DevKit)

---

<sub>UEFI Dev Kit — built for firmware engineers who would rather stay in Visual Studio.</sub>
