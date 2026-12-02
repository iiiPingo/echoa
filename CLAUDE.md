# Echoa — notes for Claude

Echoa is a volume mixer for the Windows tray: C# WinForms on .NET Framework 4.8, no NuGet packages,
Core Audio (WASAPI / MMDevice) through hand-written COM interop. It ships on its own and inside
[Minibar](https://github.com/iiiPingo/minibar). GPL-3.0 from 1.9.0 (the song finder is ported from SongRec).

## Layout
- `src/` — the app (`Echoa.csproj`). All sources are flat in this folder.
  - `CoreAudio.cs` — COM interfaces. Every method of each interface is declared in vtable order,
    including unused ones; never remove or reorder them.
  - `Engine.cs` — owns the audio thread. All COM calls go through `Post(...)` onto that thread.
  - `ShazamListen.cs` — song button: `LoopbackCapture` (all outputs), `LoopbackStream` (one output),
    `ShazamJob` (the 4 / 8 / 12 s tries).
  - `ShazamSignature.cs` — SongRec's fingerprint port plus `ShazamAudio` (peak, RMS, resample to 16 kHz).
  - `ShazamNet.cs` — the Shazam request, answer parsing, covers. `ShazamList.cs` — history (shazams.csv).
  - `App.cs` — app state and UI glue; `Panel.cs` — tray flyout; `MainWindow.cs` — main window pages.
- `tests/` — `EchoaTests.csproj` compiles `..\src\*.cs` together with the tests. It's an exe, not xUnit:
  `T("name", Fn)` for logic tests, `UI(...)` for tests that need real Windows (skipped elsewhere).
  `EchoaTests.exe live` runs `LiveCheck.cs`: real loopback capture and one real Shazam request.
- `docs/README.txt` — the user-facing readme shipped in the zip, with "NEW IN x.y.z" notes per version.

## Build and test
Windows: `dotnet build -c Release` in `src/` and in `tests/`, then run `tests\bin\Release\net48\EchoaTests.exe`.

Linux (Mono reference assemblies in `/usr/lib/mono/4.8-api`): `dotnet build` works when NuGet is reachable.
Without NuGet, compile directly with Roslyn:
```
A=/usr/lib/mono/4.8-api
R="-r:$A/mscorlib.dll -r:$A/System.dll -r:$A/System.Core.dll -r:$A/System.Windows.Forms.dll -r:$A/System.Drawing.dll -r:$A/System.Net.Http.dll -r:$A/System.Xml.dll -r:$A/Facades/netstandard.dll"
RES="-resource:src/fonts/Lexend-Medium.ttf,fonts.Lexend-Medium.ttf -resource:src/fonts/Lexend-Bold.ttf,fonts.Lexend-Bold.ttf"
CSC="dotnet <sdk>/Roslyn/bincore/csc.dll -nologo -noconfig -nostdlib -langversion:latest"
$CSC -out:EchoaTests.exe -main:Echoa.Tests -nowarn:CS0067,CS0169,CS0414,CS0649 $R $RES \
     -resource:tests/shazam-ref-peaks.txt,shazam-ref-peaks.txt src/*.cs tests/*.cs
xvfb-run -a mono EchoaTests.exe     # WinForms needs a display; prints "N passed, M failed"
```
Tests never touch real settings (logs go to a temp folder).

## Conventions
- **Line endings are CRLF** in every source and doc file. Tools that rewrite files on Linux (Python,
  sed) turn them into LF and make the whole file show as changed. Check `git diff --stat` before committing.
- Comments and UI text are short and plain, written for the user ("Nothing is playing", "Couldn't find it").
- Nothing may crash the tray app: failures go to `Log.Crash(ex)` (`%APPDATA%\Echoa\crash.log`) and Echoa keeps running.
- The network is used only when the user clicks the song button.
- Add a test for every fix, and a line to `docs/README.txt` when users can notice the change.

## Song button: how capture works (and the SteelSeries Sonar bug)
WASAPI loopback records what one render endpoint plays. Up to 1.9.0 Echoa opened loopback only on the
**default** output. Virtual mixers break that: SteelSeries Sonar adds several outputs (Gaming, Chat,
Media, Aux) and routes each app to one of them, and the default is usually "Sonar - Gaming". Music
playing on Aux or Media never reached the default endpoint, so every try was silent and the button said
"Nothing is playing".

Now `LoopbackCapture.Open` opens a `LoopbackStream` on **every active render endpoint** (the default first,
so it wins ties). Each stream keeps its own 13 s mono buffer at its own rate. `TakeAll` returns every
output's audio sorted by RMS energy (not peak: a notification ding has a high peak but little energy).
`ShazamJob` sends up to `MaxOutputsPerTry` (2) non-silent outputs per try, loudest first, so a loud game
or call on one output doesn't hide the song on another. An output that can't be opened or breaks
mid-listen is dropped. The capture fails only when no output works, and errors are logged only then.
Tests: `ShazamJobOtherOutput` and `ShazamJobTwoOutputs` use the `Heard` hook to feed several outputs.
