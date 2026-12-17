<div align="center">

# Snipnova

**Capture. Annotate. Share.**

A modern, lightweight, open-source screenshot and annotation tool for Windows and Linux, built for speed, precision, and productivity.

[![Release](https://img.shields.io/github/v/release/IgorBabayan/snipnova?style=flat-square&color=7C5CFF)](https://github.com/IgorBabayan/snipnova/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/IgorBabayan/snipnova/total?style=flat-square)](https://github.com/IgorBabayan/snipnova/releases)
[![CI](https://github.com/IgorBabayan/snipnova/actions/workflows/ci.yml/badge.svg)](https://github.com/IgorBabayan/snipnova/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-green?style=flat-square)](LICENSE)
[![Platform](https://img.shields.io/badge/Platform-Windows%20%7C%20Linux-7C5CFF?style=flat-square)](#platform-support)
[![.NET](https://img.shields.io/badge/.NET-10-512BD4?style=flat-square)](https://dotnet.microsoft.com/)
[![Avalonia](https://img.shields.io/badge/Avalonia-12-8B5CF6?style=flat-square)](https://avaloniaui.net/)

[![Website](https://img.shields.io/badge/Official_Website-Snipnova-7C5CFF?style=for-the-badge)](https://igorbabayan.github.io/snipnova/)
[![Download](https://img.shields.io/badge/Download-Snipnova-7C5CFF?style=for-the-badge&logo=github)](https://github.com/IgorBabayan/snipnova/releases/latest)
[![GameDock](https://img.shields.io/badge/Download_via-GameDock-2563EB?style=for-the-badge)](https://github.com/IgorBabayan/game-dock/releases/latest)

[Features](#features) · [Screenshots](#screenshots) · [Installation](#download-and-installation) · [Shortcuts](#keyboard-shortcuts) · [Report a bug](https://github.com/IgorBabayan/snipnova/issues)

<img src="docs/screenshots/screenshot-editor.webp" alt="Snipnova interactive screenshot editor with floating annotation toolbar" width="900" />

</div>

## Overview

Snipnova brings screen capture and image annotation together in a single, streamlined workflow. Press `Print Screen`, choose what to capture, edit the screenshot directly on your screen, and copy or save the result without switching to a separate image editor.

Designed as an alternative to traditional screenshot utilities such as Flameshot, ShareX, Lightshot, and Windows Snipping Tool, Snipnova combines a compact floating interface with customizable shortcuts and non-destructive editing.

It is useful for developers, designers, gamers, technical writers, and anyone who needs to capture and communicate information quickly.

## Features

### Screen capture

- **Rectangle** — select a custom region of the screen.
- **Active window** — capture the currently focused window.
- **Application window** — choose a specific application window.
- **Fullscreen** — capture the screen.
- Adjustable capture region, pixel dimensions, crosshair, and magnifier.
- Optional cursor inclusion and delayed capture (3, 5, or 10 seconds), subject to platform support.
- Configurable global capture shortcuts.

### Interactive screenshot editor

Edit screenshots directly within the capture overlay using a floating annotation toolbar.

| Tool | Description |
| --- | --- |
| Selection | Select, move, resize, and edit existing annotations. |
| Pencil | Draw freehand strokes. |
| Line | Draw straight lines. |
| Arrow | Point to important details with configurable arrowheads. |
| Rectangle / filled rectangle | Outline or cover an area. |
| Ellipse / filled ellipse | Draw circles and elliptical shapes. |
| Highlighter | Emphasize content with translucent strokes. |
| Text | Add formatted, editable text annotations. |
| Step counter | Add automatically numbered markers for guides and tutorials. |
| Blur | Obscure an area with adjustable blur. |
| Pixelate | Obscure details with configurable pixelation. |
| Invert | Invert colors within a selected region. |
| Eyedropper | Sample colors from the screenshot. |

Annotations remain independent, editable objects until the final image is rendered. Move, resize, duplicate, recolor, delete, and reorder annotations without permanently modifying the original capture during editing. Undo and redo changes as you work.

> **Privacy tip:** Use a fully opaque filled rectangle to conceal sensitive information. Blur and pixelation should not be relied upon for secure redaction.

### Customization and productivity

- Contextual tool properties, including color, thickness, opacity, and text formatting.
- Recent and custom colors, with persistent tool preferences.
- Customizable toolbar position, appearance, icon size, and visible tools.
- Light, dark, and system themes with configurable accent color.
- Context-aware keyboard shortcuts with conflict detection and reset options.
- System tray integration, optional startup launch, and capture notifications.

### Export and sharing

- Copy screenshots directly to the clipboard.
- Quick save, Save As, or copy and save together.
- Export as PNG, JPEG, WebP, or BMP.
- Configure the destination folder, filename pattern, and image quality where applicable.
- Pin screenshots in floating windows for reference.
- Open screenshots in an external application.

Default output settings:

| Setting | Default |
| --- | --- |
| Copy to clipboard | Enabled |
| Automatically save to file | Disabled |
| Save directory | `Pictures/Screenshot` |
| Image format | PNG |
| Filename | `Screenshot_yyyy-MM-dd_HH-mm-ss.png` |

## Screenshots

### Capture toolbar

Choose a capture mode and output options from a compact floating toolbar.

<div align="center">
  <img src="docs/screenshots/capture-toolbar.webp" alt="Snipnova capture toolbar showing capture modes and output options" width="350" />
</div>

### Screenshot annotation

Draw shapes, add text, and adjust annotation properties directly on the selected screenshot.

<div align="center">
  <img src="docs/screenshots/annotations.webp" alt="Snipnova screenshot with a rectangle and editable text annotation" width="900" />
</div>

### Settings and keyboard shortcuts

Customize capture behavior, appearance, editor preferences, and keyboard shortcuts.

| General settings | Keyboard shortcuts |
| --- | --- |
| ![Snipnova general settings](docs/screenshots/settings.webp) | ![Snipnova customizable keyboard shortcuts](docs/screenshots/keyboard-shortcuts.webp) |

## Download and installation

Visit the [official Snipnova website](https://igorbabayan.github.io/snipnova/) to explore features, screenshots, and download options.

### Install via GameDock (recommended)

[GameDock](https://github.com/IgorBabayan/game-dock) is an application launcher and manager that provides a convenient way to install, launch, and update supported applications, including Snipnova.

1. Download and install [GameDock](https://github.com/IgorBabayan/game-dock/releases/latest).
2. Open GameDock and find **Snipnova** in the application catalog.
3. Install and launch Snipnova from GameDock.

[![Download via GameDock](https://img.shields.io/badge/Download_via-GameDock-2563EB?style=for-the-badge)](https://github.com/IgorBabayan/game-dock/releases/latest)

### Manual installation

Prefer a standalone installation? Download the appropriate package from the [latest GitHub release](https://github.com/IgorBabayan/snipnova/releases/latest).

| Platform | Architecture | Package |
| --- | --- | --- |
| Windows | x64 | `Snipnova-<version>-win-x64-setup.exe` |
| Linux | x64 | `Snipnova-<version>-linux-x64.tar.gz` |
| Linux | ARM64 | `Snipnova-<version>-linux-arm64.tar.gz` |

### Windows

1. Download and run the Windows installer.
2. Launch Snipnova.
3. Press `Print Screen` to open the capture toolbar.

The Windows installer is currently unsigned, so Windows SmartScreen may display a warning. Download only from the official release page and verify the published SHA-256 checksums if needed.

If Windows Snipping Tool intercepts `Print Screen`, open **Settings → Accessibility → Keyboard** and disable **Use the Print screen key to open screen capture**, then restart Snipnova. Other screenshot applications may also need to release conflicting hotkeys.

### Linux

Download the archive matching your CPU architecture, extract it into a dedicated directory, and run the `Snipnova` executable. For example, from the download directory on x64:

```bash
mkdir -p "$HOME/.local/opt/snipnova"
tar -xzf Snipnova-*-linux-x64.tar.gz -C "$HOME/.local/opt/snipnova"
chmod +x "$HOME/.local/opt/snipnova/Snipnova"
"$HOME/.local/opt/snipnova/Snipnova"
```

The example assumes exactly one matching archive in the current directory; otherwise specify the exact filename. Use the ARM64 archive instead on ARM64 systems.

On Wayland, make sure `xdg-desktop-portal` and the appropriate desktop-specific portal backend are running. You can bind a compositor shortcut to the executable with `--capture rectangle`. For example, in Hyprland (replace `/home/USER` with your actual home path):

```ini
bind = , Print, exec, /home/USER/.local/opt/snipnova/Snipnova --capture rectangle
```

## Platform support

| Capability | Windows | Linux (X11) | Linux (Wayland) |
| --- | :---: | :---: | :---: |
| Rectangle capture | ✓ | ✓ | ✓* |
| Fullscreen capture | ✓ | ✓ | ✓* |
| Active window capture | ✓ | ✓ | — |
| Application window capture | ✓ | ✓ | — |
| Global hotkey registration | ✓ | ✓ | —** |
| Cursor inclusion | ✓ | ✓ | — |
| Startup integration | ✓ | ✓ | ✓ |

\* Wayland screen capture uses the XDG Desktop Portal and may require user consent. Availability depends on the installed portal backend.

\** Configure a desktop/compositor shortcut instead of registering a global shortcut within Snipnova.

macOS is not currently supported by the published builds.

## Keyboard shortcuts

The following are the default shortcuts. Most can be customized in **Settings → Shortcuts** (global) or **Settings → Keyboard Shortcuts** (in-app).

### Global capture shortcuts

| Action | Shortcut |
| --- | --- |
| Open capture toolbar | `Print Screen` |
| Rectangle capture | `Shift + Print Screen` |
| Active window capture | `Alt + Print Screen` |
| Application window capture | `Ctrl + Print Screen` |
| Fullscreen capture | `Ctrl + Shift + Print Screen` |

### Capture mode

| Action | Shortcut |
| --- | --- |
| Rectangle mode | `R` |
| Active window mode | `W` |
| Application window mode | `A` |
| Fullscreen mode | `F` |
| Toggle clipboard output | `C` |
| Toggle file output | `S` |
| Select whole desktop | `Ctrl + A` |

### Editor tools

| Action | Shortcut | Action | Shortcut |
| --- | --- | --- | --- |
| Selection | `V` | Highlighter | `H` |
| Pencil | `P` | Text | `T` |
| Line | `L` | Step counter | `N` |
| Arrow | `A` | Blur | `B` |
| Rectangle | `R` | Pixelate | `Shift + B` |
| Filled rectangle | `Shift + R` | Invert | `I` |
| Ellipse | `O` | Eyedropper | `G` |
| Filled ellipse | `Shift + O` | Color picker | `C` |
| Adjust capture region | `S` | Magnifier | `Z` |
| Increase / decrease thickness | `+` / `-` | Copy color | `Shift + G` |
| Increase / decrease opacity | `Shift + +` / `Shift + -` | Properties panel | `Tab` |

### Annotation and export actions

| Action | Shortcut |
| --- | --- |
| Undo | `Ctrl + Z` |
| Redo | `Ctrl + Shift + Z` or `Ctrl + Y` |
| Select all annotations | `Ctrl + A` |
| Delete selected annotations | `Delete` |
| Duplicate selected annotations | `Ctrl + D` |
| Copy / paste annotations | `Ctrl + Shift + C` / `Ctrl + V` |
| Clear all annotations | `Ctrl + Shift + Delete` |
| Confirm text editing | `Ctrl + Enter` |
| Copy screenshot | `Ctrl + C` |
| Copy and finish | `Enter` |
| Quick save | `Ctrl + S` |
| Save As | `Ctrl + Shift + S` |
| Copy and save | `Ctrl + Alt + S` |
| Pin screenshot | `F2` |
| Open with external application | `Ctrl + O` |
| Cancel / deselect | `Esc` |

Shortcuts are context-aware: the same key can perform different actions during capture, annotation selection, text editing, or region adjustment. The complete shortcut catalog is available in the application settings.

## Built with

- **C# / .NET 10** — application and core logic.
- **Avalonia UI 12** — cross-platform desktop interface.
- **CommunityToolkit.Mvvm** — MVVM architecture.
- **SkiaSharp** — image rendering and annotations.
- **Microsoft.Extensions.DependencyInjection** — dependency management.
- **Tmds.DBus.Protocol** — Linux desktop portal integration.
- **xUnit v3** — automated testing.
- **GitHub Actions** — continuous integration and release packaging.

## Build from source

Prerequisites: .NET 10 SDK (10.0.100 or a compatible later feature band), a Git client supporting SHA-256 repositories, and the native desktop dependencies for your platform.

```bash
git clone https://github.com/IgorBabayan/snipnova.git
cd snipnova
dotnet restore Snipnova.sln
dotnet build Snipnova.sln --configuration Release
dotnet run --project src/Snipnova.Desktop/Snipnova.Desktop.csproj
```

Run automated tests:

```bash
dotnet test --solution Snipnova.sln --configuration Release
```

### Project structure

```text
src/
├── Snipnova.Core/              # Domain models, capture and editor logic
├── Snipnova.Application/       # Application services and view models
├── Snipnova.Infrastructure/    # Storage, image rendering and settings
├── Snipnova.Desktop/           # Avalonia desktop UI
├── Snipnova.Platform.Windows/  # Windows integration
└── Snipnova.Platform.Linux/    # X11 and Wayland integration
tests/                          # Automated tests
installer/                      # Windows installer
packaging/                      # Linux packaging and release scripts
```

## Contributing

Suggestions, bug reports, and contributions are welcome. Please open an [issue](https://github.com/IgorBabayan/snipnova/issues) to report a problem or propose an improvement. Include your operating system, desktop session (on Linux), Snipnova version, and reproduction steps when reporting a bug.

For code contributions, fork the repository, create a feature branch from `development`, run the tests, and submit a pull request.

## License

Snipnova is distributed under the [MIT License](LICENSE).

Copyright © 2026 Igor Babayan.

---

<div align="center">

**If Snipnova helps you, consider giving the project a ⭐ on GitHub.**

[Official website](https://igorbabayan.github.io/snipnova/) · [Download](https://github.com/IgorBabayan/snipnova/releases/latest) · [GameDock](https://github.com/IgorBabayan/game-dock/releases/latest) · [Issues](https://github.com/IgorBabayan/snipnova/issues) · [Source code](https://github.com/IgorBabayan/snipnova)

</div>
