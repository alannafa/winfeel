# WinFeel

WinFeel makes a mouse on a Mac move the cursor the way it does on Windows.

Windows and macOS turn the same hand movement into different cursor movement. A quick flick goes further on one than
the other, and a slow drift feels different too. If you switch between them, or moved from Windows to a Mac, the mouse
feels a bit off. WinFeel changes the Mac's mouse curve to match.

There are two small programs:

- **WinFeel for Mac** changes the mouse curve. It has two built-in curves, and it can load your own.
- **WinFeel Recorder for Windows** is optional. Run it on your own Windows PC for about a minute and a half and it
  saves one small file with how your mouse moves your cursor there. Load that file in WinFeel on the Mac and the Mac
  copies your curve instead of a general one.

You don't need the recorder. Without it, WinFeel uses a built-in "Windows default" curve.

Free and open source (MIT licence). The programs are small enough to read in an afternoon.

## What you do

### 1. Mac (everyone)

1. Download `WinFeel-1.1.zip` from the Releases page and unzip it.
2. Drag **WinFeel** to your Applications folder and open it.
3. macOS will say it could not verify WinFeel. This is normal: the app isn't signed with a paid Apple developer
   account. To open it anyway:
   1. Click **Done** on the warning (not Move to Trash).
   2. Open **System Settings > Privacy & Security** and scroll down to the Security section.
   3. Next to "WinFeel was blocked to protect your Mac", click **Open Anyway**.
   4. Enter your password or use Touch ID, then click **Open Anyway** again.

   If you prefer Terminal: `xattr -d com.apple.quarantine /Applications/WinFeel.app`, then open it.
4. A window opens. After that WinFeel lives in the menu bar. Pick **Windows default** or **Flat**, and adjust **Speed**
   until it feels right. Start at 1.00.

WinFeel works with any mouse that isn't made by Apple. Apple mice and trackpads are left alone.

### 2. Windows (optional, to record your own curve)

1. Download `WinFeelRecorder-1.0.zip` from the Releases page and unzip it. There is nothing to install and it does
   not need administrator rights. It runs on normal (x64) and ARM64 Windows PCs.
2. Double-click `WinFeelRecorder.exe`. Windows may show **Windows protected your PC** because the program has no paid
   publisher signature. Click **More info**, then **Run anyway**. (If your PC runs "Smart App Control" and refuses
   to start it with no way past, build it yourself: see "Build it yourself" below.)
3. Click **Start** and move the mouse you want to measure. Use the mouse and surface you normally use. The program
   picks the mouse that moves. Do the four parts, 15 seconds each: slow, normal, quick and flicks. Keep the cursor
   off the edges of the screen.
4. At the end it shows how much of your speed range it saw. Click **Record 15 more seconds** if a speed is missing,
   then **Save...**. It saves one file of about 200 KB. Nothing is saved until you click Save.
5. Move the file to your Mac (email it to yourself, a USB stick, any way you like).
6. In WinFeel on the Mac, click **Load my Windows curve...** and pick the file. WinFeel fits a curve to your
   measurements, shows how well it matches, and switches to it.

Record with the same Windows settings you use day to day (the pointer speed slider and "Enhance pointer precision").
The recorder writes these settings into the file so you can check later what you measured.

## How to undo it

- **Mac:** turn the switch in WinFeel off, or choose Quit. Your Mac's own mouse curve comes straight back. To remove
  WinFeel completely, turn off "Open at login", quit it and drag it to the Trash. Click **Remove it** to forget a
  loaded Windows curve.
- **Windows:** close the recorder and delete `WinFeelRecorder.exe` and the file you saved. It changed nothing on your
  PC.

## What it reads

**On the Mac**, WinFeel sets the mouse speed curve for non-Apple mice inside macOS. It doesn't read your keys, clicks,
windows or files, and it has no code that uses the network. The only file it ever reads is the one you pick in
**Load my Windows curve...**. It doesn't use the Accessibility or Input Monitoring permissions, and macOS has not
asked for any when we use it. It keeps your choices (on or off, curve, speed, a loaded curve) in its own preferences.

**On Windows**, the recorder reads, while its window is open:

- how far your mouse moved, in the mouse's own units (raw movement counts), and when
- where Windows put the cursor on the screen after each move
- the size and scaling of the screen the cursor is on
- the mouse's USB or Bluetooth maker and product code (for example `VID_046D PID_B02A`), nothing else about it
- the Windows mouse settings: the pointer speed slider, "Enhance pointer precision", and the acceleration curve

It doesn't read keys, clicks, window titles, program names, file names, your user name or your computer name. It
doesn't send anything over the network, doesn't install anything and doesn't start by itself. The file it saves is
plain text: open it in any editor to check. The exact format is in [docs/FILE_FORMAT.md](docs/FILE_FORMAT.md). It
only listens for mouse movement (Windows "Raw Input") and never moves your cursor or sends input.

## What it doesn't fix

- **Lag.** If the cursor feels late, WinFeel doesn't change that. It changes how far the cursor goes, not how fast it
  reacts.
- **Clicks that don't register,** stutter and dropped frames. These come from the mouse, the game or the Mac, not
  from the curve.
- **Other feel differences.** Scrolling, the shape of the cursor and your display's refresh rate are not touched.
- **Perfect copies.** The loaded curve follows your measurements, but it's a smooth curve fitted to them, not a copy
  of the Windows table. In our test it stayed within 9% of the known curve at every speed (details below). A game that
  reads the mouse directly, ignoring macOS settings, won't be changed by WinFeel.
- **Anti-cheat.** We haven't checked WinFeel against any game's anti-cheat. Use your own judgement for online games.

## How well does it work?

The test in `tests/roundtrip.sh` plays a known Windows-style curve through the same code the recorder uses, writes the
file, loads it the way the Mac app does and compares:

| Known curve | Loaded curve, difference at 200 to 18,000 counts a second |
|---|---|
| Windows-style table, 1920 px wide screen | worst 8.8%, typical 3.9% |
| Same curve, 2560 px wide screen | worst 8.8%, typical 3.9% |
| No acceleration | worst 0.5% |

The Windows recorder's own check of the numbers it measures (before any fitting) is within 3% of the known curve at
every speed. The test uses made-up mouse movement, because a script can't make a real mouse move. It hasn't been
run with a person holding a mouse.

The built-in "Windows default" was measured with one mouse, a Logitech M650, on one Windows laptop with a 125 Hz
report rate. Your PC may differ, which is the reason to record your own.

## Build it yourself

You need nothing but what comes with the system.

**Mac** (macOS 13 or newer, Xcode command line tools): `zsh mac/build.sh`. It builds a universal app, runs the
self-test and writes `WinFeel-1.1.zip` to `~/Library/Caches/winfeel-public/`. It signs the app with the "ad hoc"
signature only. Run `zsh tests/roundtrip.sh` to run the full round-trip test.

**Windows** (any x64 or ARM64 PC, no installs): `powershell -ExecutionPolicy Bypass -File windows\build.ps1`. It uses the
C# compiler that comes with Windows, runs the self-test (39 checks) and writes `windows\bin\WinFeelRecorder.exe`.

A program you build on your own PC isn't blocked by SmartScreen or Smart App Control the way a downloaded one can be.

## Files

| Path | What it is |
|---|---|
| `mac/WinFeel.swift` | The Mac app: window, menu bar item, and the code that sets the mouse curve |
| `mac/CurveFile.swift` | Reads a recording and fits a curve to it |
| `mac/CurveFileChecks.swift` | Self-tests for the loader, and the `--fit` command used by the round-trip test |
| `windows/src/` | The recorder (C#): capture, window, tests, and a stand-in session for the round-trip test |
| `tools/mouse_gain.py` | The same reading of a recording in plain Python, for checking the numbers |
| `tests/` | The round-trip test and the recordings it uses |
| `docs/FILE_FORMAT.md` | What is in a recording file |

## Licence

MIT. See [LICENSE](LICENSE). Made by Blendlogic. Use it, change it, share it; there is no warranty.
