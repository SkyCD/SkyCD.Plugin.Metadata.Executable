# Executable File Facts and Icons for SkyCD

See executable version information and, where available, the program or launcher icon in your catalog.

## Install and use

Open **Options → Plugins → Browse** in SkyCD 3. Search for **Executable File Facts and Icons**, install it, and restart SkyCD. Scan or rescan the media you want the plugin to inspect.

## Supported formats

- [Windows Portable Executable (`.exe`, `.dll`, `.scr`, PE-formatted `.com`)](https://learn.microsoft.com/en-us/windows/win32/debug/pe-format)
- [Apple Icon Image (`.icns`)](https://en.wikipedia.org/wiki/Apple_Icon_Image_format)
- [AppImage (`.appimage`)](https://docs.appimage.org/reference/architecture.html)
- [Desktop Entry launchers (`.desktop`)](https://specifications.freedesktop.org/desktop-entry-spec/latest/)

## Run the tests

With the .NET 10 SDK and read access to the SkyCD GitHub Packages NuGet source, run:

    dotnet test tests/SkyCD.Plugin.Metadata.Executable.Tests/SkyCD.Plugin.Metadata.Executable.Tests.csproj -c Release

## License

[MIT](LICENSE). The [original SkyCD notice](NOTICE-SkyCD-BSD-2-Clause.txt) applies to code extracted from SkyCD. Bundled dependencies retain their own licenses.
