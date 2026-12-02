<p align="center"><img src="docs/logo.png" width="96" alt="Echoa logo"></p>
<h1 align="center">Echoa</h1>
<p align="center">A small, fast volume mixer for the Windows tray.</p>
<p align="center"><a href="../../releases/latest"><b>Download the latest release</b></a></p>

## Features
- One click makes a device the Windows default output.
- Per-app volumes with icons, for every device.
- Stops a device (like a USB headset) from taking over the default when it connects.
- Remembers volumes per device and per app, plus auto-switch rules.
- Now playing strip with cover art and media controls.
- Dark, OLED and Light themes, and scroll on the tray icon to change volume.

Formerly called **Sip**. Old Sip settings are copied over on first start.

## Install
Get it from [Minibar](https://github.com/iiiPingo/minibar), or download the zip from [Releases](../../releases/latest), unzip it into its own folder and run `Echoa.exe`. If SmartScreen warns, click **More info > Run anyway** (the exe is unsigned).

Windows 10/11, nothing else to install. Release notes are on the [Releases](../../releases) page.

## Build
C# WinForms, .NET Framework 4.8.
```
cd src
dotnet build -c Release
```
On Linux it builds against Mono (`mono-devel`).

## Third-party
- [Lexend](https://fonts.google.com/specimen/Lexend), SIL Open Font License 1.1 (`src/fonts/OFL.txt`).

## License
PolyForm Noncommercial 1.0.0: free for non-commercial use. See `LICENSE`.
