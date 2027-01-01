Echoa 1.16.1: volume mixer for the tray (formerly Sip)
======================================================

NEW IN 1.16.1 (everything since 1.11.0)
Flyout
- New layout. The current output is on top with its battery, volume and apps; the others are in one list below. Click one to switch to it.
- Drag an app onto an output to play it there, and back again. Its row tells you if the app has to restart first. Right-click > Play on does the same.
- Right-click an app to pin it to the top. Middle-click the tray icon to mute.
- App sliders on the current output show how loud each app is right now.
- Opens above a taskbar that hides itself, on any edge and any screen.
Look
- Liquid glass on the flyout, menus and window. Settings > Glass turns it off or changes how clear it is, how it moves and what follows the mouse.
- OLED is fully black with thin lines. The Light theme is off for now: if you used it, you get Dark.
- Ctrl +, Ctrl - and Ctrl 0 change the size, and so does dragging the flyout's free corner.
- Nothing is drawn while nothing moves.
Window
- New order: Outputs, Microphones, Apps, Songs, Settings. Own title bar with back and forward (mouse buttons 4 and 5 work too).
- "When it connects" is one choice for each output: Windows picks, switch to it, or don't switch.
- Found songs are grouped by day, and a new one opens as a card in the flyout. An optional shortcut finds a song without opening it.
- Clearer names: two outputs with the same Windows name are told apart. Arabic and Hebrew names read the right way.
Fixed
- An app moved to another output and back shows once, in the right place, and keeps its sound.
- A found song no longer gets lost after one failed request.
- The glass comes back after sleep, a locked PC or a change of screens.

NEW IN 1.11.0
- Cleaner device names. Windows' "2- " in front of a name and the "(2- ...)" tacked on the end are hidden. Your own name from the Devices page always wins. Long names end in "..." and show the full name when you point at them.
- Headphone battery from Juice. If Juice is running, a small percentage shows next to your headphones in the flyout (amber at 25% or less, red at 15% or less). It only reads the file Juice writes, and shows nothing when it can't be sure which device it is. Turn it off in Settings > Flyout.
- Move an app to another output. Right-click an app in the flyout, choose Move to, and pick an output or Default. Apps that were moved get a small arrow on their icon. It uses the same Windows setting as Settings > Sound > Volume mixer; if your Windows doesn't allow it, the item is simply not there.

NEW IN 1.10.0
- New premium look: a gradient background with a soft accent glow in Dark, OLED and Light, glass cards, and sharp drawn icons.
- Settings are now equal, centred cards, with a new Size setting (90, 100, 115 or 130 percent).
- The Devices page shows details on a card, and the active bars have a soft glow.
- Focus outlines show only when you move with Tab or the arrow keys.
- Echoa follows Minibar's Apply theme to all apps.

NEW IN 1.9.2
- Crisp vector Shazam logo for the song-finder button in the Now Playing strip, scaled cleanly across
  Dark, OLED and Light themes.
- Hovering the Shazam button shows a clean themed label ("Shazam", or "Cancel Shazam" while listening).
- Smooth Shazam-style listening animation with expanding concentric pulse rings and a subtle breathe
  effect that stops immediately when idle, finished or hidden.
- Clicking a found song in the strip opens a compact Song Found card inside the flyout with rounded
  cover art, title, artist, album (when available), and YouTube, Spotify and Copy buttons, without
  closing the flyout.

NEW IN 1.9.1
- The song button now works with SteelSeries Sonar, Voicemeeter and other virtual mixers. It listens to
  every output at once, not only the default one, so music on Sonar's Media or Aux channel is heard while
  Gaming is the default. The loudest output gets tried first, then the next loudest, so a loud game or
  call on one output doesn't hide the song on another. Thanks to ISdook for the fix.

NEW IN 1.9.0
- "What song is this?": a song button in the flyout's Now playing strip. Click it and Echoa listens to
  what your PC is playing (not your microphone) and finds the song with Shazam. It works for games,
  videos and streams too: with nothing in Now playing, the flyout shows a small strip with just the button.
  The button pulses while it listens; click it again to stop. It tries after about 4 seconds, again at
  8 and 12 seconds, then says "Couldn't find it". With no sound at all it says "Nothing is playing".
- A found song shows its cover, title and artist, with YouTube and Spotify buttons.
  Click the title to copy "Artist - Title".
- New Shazams page in the main window (Ctrl+5): every song Echoa found, newest first, with YouTube,
  Spotify and Forget on each row, and Clear all (click it twice).
- Settings has "Shazam button in the flyout" (on by default) to hide the button.
- Finding the same song again within 10 minutes doesn't add a second row.
- Echoa is now open source under GPL-3.0 (LICENSE.txt), because the song finder is ported from SongRec,
  which is GPL-3.0. The source is at github.com/iiiPingo/echoa.
- Tip: it finds songs best from the middle or the chorus. Anime openings and other songs with popular
  covers can come back as a cover version; try again further into the song.
- Echoa only goes online when you click the button. It sends Shazam a small fingerprint of the sound,
  never the sound itself. It uses Shazam's unofficial endpoint, the same way the open-source SongRec app
  does, so it could stop working if Shazam changes it.
- Your finds are kept in %APPDATA%\Echoa\shazams.csv and their covers in %APPDATA%\Echoa\shazam\.
  Updates never replace them.
- The main window's sidebar folds to icons, like Tonic's: click the Echoa logo at the top. It slides
  open and shut, shows each page's name as a tooltip while folded, and remembers how you left it.
  The logo at the top is now Echoa's bean on its own, and the version sits at the bottom of the sidebar.


NEW IN 1.8.0
- Settings has a Theme picker: Dark (the usual look), OLED (pure black, great on OLED screens) and Light.
  It's the same as Minibar's. The main window, the flyout, the menus and the title bar all switch right away.
- Your choice is saved as theme= in settings.ini (dark, oled or light).
- Echoa now uses Lexend, the same font as Minibar. It's built into Echoa.exe, so nothing is installed.
  Its license is in Lexend-OFL.txt.

NEW IN 1.7.2 (a full round of bug fixes)
- Alt+F4 on the flyout just closes it. It used to break the flyout and Exit until Echoa was killed.
- Touchpad scrolling changes the volume at the normal speed instead of about 10 times too fast.
- The Inputs page scrolls, so every microphone can be reached.
- A name you're typing always stays with the right device.
- Sliders let go when something interrupts a drag (like Alt+Tab).
- The flyout can't open behind the taskbar, and ramp-up can't get stuck at a low volume.
- Your settings are safe if the file is briefly locked at startup.
- If you move or rename Echoa, Start with Windows shows as off. Turn it on to fix it.
- Echoa reconnects by itself when the Windows Audio service restarts.
- Smaller fixes: tray tooltip, failed device switches, drop-down text, window size and maximize.

NEW IN 1.7.1
- The version number is clean again (no long code after it).
- Accent colours stay visible at any window size. They used to get covered when the window was made wider.
- In a narrow window, setting descriptions end in "..." instead of being cut in half.

NEW IN 1.7
- A small arrow at the right of your main output in the flyout turns minimal mode on and off:
  the other outputs fold away (or open back up) with a smooth animation, and the flyout resizes with it.
  Same setting as "Simple flyout" on the Settings page. Enter on the main output does it from the keyboard.

NEW IN 1.6.1
- Right-click menus have rounded corners and rounded hover highlights on Windows 11
  (Windows 10 keeps square menus).

NEW IN 1.6
- Smooth scrolling in the flyout and the main window's lists (touchpads scroll by the pixel).
- "Echoa.exe --exit" closes a running Echoa cleanly (Minibar uses it for Stop and updates).

New in 1.5.1
------------
- The mic toggle now sits where the Echoa logo was. Muted = the button lights up in your accent colour.
- Click the mic's name to open a small mic picker inside the flyout (no more right-click menu).

New in 1.5
----------
- Mic controls in the flyout footer: a mute button for your default mic, its name, and a Test button
  that shows a live level bar (in your accent colour) while you talk.
- The "When it disconnects, switch to" list on the Devices page is now dark like the rest of Echoa.

Install / update
----------------
Coming from Sip: exit Sip first (right-click its ring > Exit Sip). Echoa brings over all of Sip's settings
by itself the first time it starts, and moves "start with Windows" to Echoa. The old Sip folder can be deleted.

1. Close the old Echoa first (right-click the ring > Exit Echoa), then unzip over it and run Echoa.exe. Your settings carry over.
   If Windows SmartScreen warns, click "More info" > "Run anyway" (it's unsigned).
2. Echoa puts its ring on the taskbar by itself the first time it runs (Windows 11 normally hides new
   tray icons in the ^ overflow). It may take a few seconds to move out. If it ever doesn't:
   Settings > Personalization > Taskbar > Other system tray icons > Echoa: On.
   If you hide it yourself later, Echoa respects that.
3. Everything is a click away. The only shortcut is the optional one for songs (Settings > Song shortcut), off until you set it.

The flyout (click the ring, or Win+B then Enter)
-------------------------------------------------
- Now playing (top): cover art, title, artist, previous / play-pause / next for whatever Windows sees playing.
  Turn it off in Settings. Echoa only checks it while the flyout is open.
- The current output is on top on its own card. The others are rows below it: name, mute button and slider.
- Click a device row to make it the Windows default (console, multimedia and communications).
- The current output's apps sit open under it. Drag one onto another output to play it there. Click an app's icon to mute it.
  White app names are playing right now; grey ones are idle.
- Other devices stay closed. Their "3 apps" chip opens their apps without switching.
- Scroll over any slider to nudge it by 2. Scroll over the tray ring to change the default device's volume.
- A small tick on a device's slider marks its volume limit (when limits are on).
- Right-click a device: make default, show its apps, play test sound, don't let it take over, hide, device settings.
- Right-click an app: mute, forget its remembered volume, hide it.
- Footer (bottom): the mic button mutes or unmutes your default mic (red = muted).
  Click the mic's name to pick another mic, or open Microphone settings. Esc or a click outside closes the picker.
  Test shows a live level bar for that mic; talk and it moves. Stop, closing the flyout, or 30 seconds ends it.
  While the test runs Windows shows its "microphone in use" icon, because Echoa is listening to measure
  the level. Nothing is recorded or saved. With the mic controls off, the footer shows the Echoa logo again.
- The gear opens the main window. Clicking anywhere else, or Esc, closes the flyout.

Keyboard: Up/Down (or Tab) move, Left/Right change by 2 (Shift or PageUp/PageDown: 10),
Enter makes a device default (on an app: mute), Shift+Enter opens a device's apps,
Space or M mutes, the Menu key opens the right-click menu, Esc closes.

The main window (gear in the flyout, or right-click the ring > Open Echoa)
-------------------------------------------------------------------------
Outputs      Pick an output on the left, then:
             - Name in Echoa: your own name for it (leave empty for the Windows name)
             - When it connects: Windows picks, Switch to it, or Don't switch
             - When it disconnects, switch to: another output of your choice
             - Volume limit: Echoa never lets it get louder than this
             - Show in the flyout: turn it off for an output you never pick by hand
             - Play test sound: a short chime on just that output
             Outputs that aren't connected but have settings are listed too, so you can change them any time.
Microphones  Click one to make it the default. Mute button and volume slider for each.
Apps         Remembered volumes, hidden apps and pinned apps.
Songs        What the song button found, by day. Point at a song for its buttons.
Settings     Look, glass, size, accent colour and a switch for every feature. Everything takes effect right away.

Notes on how things behave
--------------------------
- Device volume memory: when a device reconnects, Echoa puts back its last volume,
  even if a Bluetooth headset pushes its own level right after connecting.
- App volume memory: only volumes you set in Echoa are remembered, so a game resetting itself can't overwrite them.
- Take-over block: if a marked device becomes the default within 10 s of connecting and you didn't ask for it,
  Echoa switches straight back. Choosing it yourself always works.
- Ramp-up: when the output switches to headphones or a headset, the volume starts at a quarter and eases up
  over about a second. Moving the volume yourself stops it.
- Mic test: only runs while you've pressed Test and the flyout is open; otherwise Echoa never opens the mic.
- Running Echoa.exe again opens the main window. It can be resized or maximized and remembers its size.

Not in this version
-------------------
- Ducking music while someone talks: left for later (doing it properly needs constant level checks).
- Hearing yourself back through the speakers during the mic test: left out (echo and feedback risk).

Files
-----
%APPDATA%\Echoa\settings.ini   settings, remembered volumes, per-device rules (edit only while Echoa is closed)
%APPDATA%\Echoa\crash.log      anything that went wrong (Echoa keeps running)
%APPDATA%\Echoa\shazams.csv   songs the song button found (time, title, artist, Spotify link, cover link)
%APPDATA%\Echoa\shazam\       their cover pictures

Building
--------
source\ builds with: dotnet build -c Release (needs .NET Framework 4.8 reference assemblies;
the csproj points FrameworkPathOverride at Mono's, which is how it's built on Linux).
logo\make_ico.py regenerates echoa.ico (python3 make_ico.py echoa.ico).
