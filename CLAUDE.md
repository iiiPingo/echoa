# Echoa

Volume mixer for the Windows tray (replaces EarTrumpet). C# WinForms, .NET Framework 4.8, no packages. This repo is named `sip` because Echoa was called Sip until 1.4; Minibar checks `echoa` first, then `sip`.

## Build and test
- `cd src && dotnet build -c Release`. On Linux it builds against Mono's reference assemblies (`mono-devel`).
- Version lives in `src/Echoa.csproj` (`<Version>`). Bump it every release; Minibar compares it with the GitHub tag.
- Release asset: `Echoa-x.y.z.zip` containing `Echoa/Echoa.exe`, `Echoa.exe.config`, `README.txt`, `Lexend-OFL.txt` (copy of `src/fonts/OFL.txt`, since 1.8.0).
- Settings: `%APPDATA%\Echoa\settings.ini`. Errors go to `crash.log` there. Never touch these in code or commits.

## Gotchas
- Core Audio (COM) runs on one dedicated MTA worker thread with a work queue. Callbacks only enqueue; never do COM work in a callback.
- Tag your own changes (event-context GUID) so you ignore their echoes.
- Now playing uses raw WinRT vtable calls through `RoGetActivationFactory`. Verify IIDs and slot numbers before changing anything there.
- `TextRenderer.MeasureText` with EndEllipsis + `Size.Empty` collapses on real Windows. Use `NoPrefix | SingleLine | NoPadding`.
- Own `Shell_NotifyIcon` (version 4) instead of `NotifyIcon`, for Win+B/Enter, scroll and TaskbarCreated re-add.
- `Echoa.exe --exit` closes it cleanly (window message `Echoa.Exit.v1`). Minibar's Stop and updates rely on it. Keep it working.
- Logo scripts are not in this repo; `src/echoa.ico` is the built icon.

## Working rules (all Pingo apps)
- Apps: Echoa, Fizz, Juice, Pour, Pulp, Minibar. Minibar is the hub that finds, installs, starts, stops and updates the others from GitHub releases (iiiPingo/<app>). Don't change how an app is named, found, installed, updated or closed without checking it still works with Minibar.
- Never rely on the exe's file name. Discord and browsers rename downloads to `Echoa (2).exe`. Identify an app by its version resource (ProductName), not by `<App>.exe`.
- Every release needs a zip with the app name in its file name, containing `<App>.exe`. Bump the exe's version every release.
- Never touch user data (settings.ini, logs, history, databases).
- This repo is public: never commit secrets, tokens, personal paths, build output (`bin/`, `obj/`), crash logs, settings.ini or nuget.config.
- Work on a branch. Don't push, open a PR or publish a release until the owner says so.
- Add a test for each fix that can be tested off Windows. At the end, list what can only be checked on real Windows (COM, WinRT, tray, UAC, shortcuts).
- If unsure a fix is safe, report it instead of changing it.
- Keep README text in plain words; mention what's new each version.
- Explain changes simply, in plain language.

## Theme (Dark / OLED / Light, since 1.8.0, same as Minibar 2.1.1)
- `theme=dark|oled|light` in settings.ini (default dark, unknown = dark), applied in `App` at start and live by `App.SetTheme` (flyout `EchoaPanel.ApplyTheme`, window `MainWindow.ApplyTheme`).
- Every colour comes from `Palette` in `Theme.cs` through `Theme.*` (Bg, Nav, Card, CardSoft, CardHi, CardHover, RowIdle, NavHover, Field, Chip, Border, Hairline...). No `Color.FromArgb` greys outside Theme.cs; a new colour is a new token with a value in all three palettes. `Palette.Dark` must stay value-for-value the original look (a test checks it).
- `Theme.Ink`/`KnobOn` = dark on accent fills. `Theme.AccentText` = accent as text or thin glyph (darker on Light). `Ux.Edge` draws the 1px `Theme.Hairline` on OLED/Light (nothing on Dark).
- Live switch: owner-drawn controls repaint; native controls get Back/ForeColor remapped by role (`Theme.Remap`), read for the whole tree first, then set (children inherit colours, so remapping in one pass double-maps). Title bar via `Theme.ApplyTitleBar`; OLED/Light draw a 1px hairline across the top of the main window. `Ux.Dark`/`Ux.Retheme` swap DarkMode_Explorer / Explorer scrollbars. The tray icon follows the taskbar, not the theme.
- Font (since 1.8.0): Lexend Medium/Bold embedded from `src/fonts` (same files as Minibar), loaded by `AppFonts` in Theme.cs; `Theme.Ui/UiSemi/UiTitle` fall back to Segoe UI if it fails. Lexend Bold has only a Bold face: never `new Font(someUiFont, FontStyle.Bold)`, use `Theme.UiSemi`. The tests csproj embeds the fonts too.
- Tests: `tests/ThemeTests.cs`. `EchoaTests.exe render <dir>` writes every page and the flyout in each theme.
