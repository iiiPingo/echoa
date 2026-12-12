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
- A song button that finds what your PC is playing (games, videos, streams), with a history page.
- Dark, OLED and Light themes with a soft gradient look, an accent colour and four text sizes (Settings > Look > Size).
- Follows Minibar's "Apply theme to all apps" while it is running.
- Scroll on the tray icon to change volume.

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

## Song finder
The song button uses Shazam's unofficial endpoint, the same way [SongRec](https://github.com/marin-m/SongRec) does. It only goes online when you click it and sends a fingerprint, never the audio. It could stop working if Shazam changes that endpoint.

## Third-party
- [Lexend](https://fonts.google.com/specimen/Lexend), SIL Open Font License 1.1 (`src/fonts/OFL.txt`).
- The song fingerprint and Shazam request are ported from [SongRec](https://github.com/marin-m/SongRec) by marin-m, GPL-3.0.

## License
GPL-3.0 from 1.9.0, because the song finder is ported from SongRec (GPL-3.0). See `LICENSE`. Copyright (c) 2026 Anas (iiiPingo). Versions up to 1.8.0 were released under PolyForm Noncommercial 1.0.0.
