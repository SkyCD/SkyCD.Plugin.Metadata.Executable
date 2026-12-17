[![License](https://img.shields.io/github/license/SkyCD/SkyCD.Plugin.Metadata.Executable?style=flat-square)](LICENSE)
[![Latest release](https://img.shields.io/github/v/release/SkyCD/SkyCD.Plugin.Metadata.Executable?style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Executable/releases)
[![Build status](https://img.shields.io/github/actions/workflow/status/SkyCD/SkyCD.Plugin.Metadata.Executable/nuget.yml?branch=main&style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Executable/actions/workflows/nuget.yml?branch=main)
[![Downloads](https://img.shields.io/github/downloads/SkyCD/SkyCD.Plugin.Metadata.Executable/total?style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Executable/releases)
[![SkyCD v3.0+](https://img.shields.io/badge/SkyCD-v3.0%2B-blue?style=flat-square)](https://github.com/SkyCD/SkyCD/releases)

# Executable File Facts and Icons

See which programs are in your catalog and what they are. For [Windows](https://www.microsoft.com/en-us/windows) programs the plugin reads the name, version and company the file itself carries, and it stores a small preview of the program's icon so the catalog can show both offline. Icons are also picked up from [macOS](https://www.apple.com/macos/) icon containers, [AppImage](https://docs.appimage.org/) packages and Linux desktop launchers. The plugin only reads files; it never changes them.

## What this plugin supports

### Windows executable details

For `.exe`, `.dll`, `.scr` and `.com` files, the plugin records:

- the executable family: `pe` for a modern Windows image, `mz-16` for a plain DOS program
- the architecture: `x64`, `x86`, `arm64`, `arm`, `ia64` or `thumb`
- whether the file runs as a program or is only a library
- whether the program is a [.NET](https://dotnet.microsoft.com/) program
- the image format: `PE32` or `PE32+`
- the version details the file carries, when present: file version, product version, company name, product name, file description, original file name, internal name and copyright notice
- the icon facts of the file: how many icon images it carries and the width and height of the largest one

The details appear on the item's Properties page (Alt+Enter).

### Icons from executable files

- Windows programs: the program's own icon, read from its icon resources
- macOS `.icns` containers: the largest standalone PNG or JPEG chunk inside
- AppImage packages: the `.DirIcon` stored in the package's appended disc image

Source icon images up to 256 by 256 pixels are decoded, then each icon is stored as a PNG preview at most 128 pixels per edge and shows as the item's thumbnail in the catalog.

### Launcher icons

For [Desktop Entry](https://specifications.freedesktop.org/desktop-entry-spec/latest/) launchers (`.desktop`), the plugin resolves the icon named in the launcher's `Icon=` key. It looks beside the launcher or in the icon theme folders on the same volume, and stores the icon as a PNG preview. Only PNG and JPEG icons are read. The launcher file must be present on the machine doing the scan; an entry that is only in the catalog contributes no icon.

## Not supported and limits

- Version details cover Windows executables only; plain Linux and macOS binaries carry no version values.
- A plain Linux or macOS executable file carries no icon of its own, so it gets no preview.
- AppImage packages that use the squashfs payload format are not supported; they get no icon.
- Older `.icns` chunk types are skipped rather than converted, so such a container may yield no icon.
- Files above 512 MiB are skipped for metadata and above 64 MiB for icon extraction.
- Each published text value is truncated to 512 characters.
- Source icon images are capped at 256 by 256 pixels and the stored PNG preview is at most 128 pixels per edge; at most 64 images are inspected per file, and a single icon resource above 4 MiB is skipped.
- The plugin reads only. It adds no export format and never writes to your files.
- Damaged or crafted files produce no values and no error; indexing continues.

## Installation

### From the SkyCD marketplace (recommended)

1. Open SkyCD and go to **Options → Plugins**.
2. Search for "Executable File Facts and Icons" in the marketplace and choose **Install**.
3. SkyCD activates the plugin; restart is not required.

### Manual installation

1. Download the latest `SkyCD.Plugin.Metadata.Executable` package from the [releases page](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Executable/releases). Package files are named like `SkyCD.Plugin.Metadata.Executable.0.1.5.nupkg`.
2. Extract it and copy the plugin files into a new folder under your SkyCD plugin folder (set under **Options → Plugins → Plugin folder**). The `lib` folder of the package holds the plugin assembly and the runtime libraries it needs.
3. In **Options → Plugins**, rescan the plugin folder if SkyCD does not pick the plugin up.

## Contributing

- Report bugs and request features through [GitHub Issues](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Executable/issues).
- To fix a bug or add a feature, fork the repository and open a pull request against `main`.
- Development setup: the current .NET SDK. Restore requires access to the [SkyCD GitHub Packages feed](https://nuget.pkg.github.com/SkyCD/index.json); the plugin references SDK packages only, so no host checkout is needed.
- Build and test, per project (the repository has no solution file):

      dotnet build src/SkyCD.Plugin.Metadata.Executable/SkyCD.Plugin.Metadata.Executable.csproj -c Release
      dotnet test tests/SkyCD.Plugin.Metadata.Executable.Tests/SkyCD.Plugin.Metadata.Executable.Tests.csproj -c Release

- Format gate, per project: `dotnet format <project file> --verify-no-changes`.
- The tests build synthetic executable images in memory; no binary fixtures are checked in.