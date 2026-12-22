# Recording file format

WinFeel Recorder saves a plain text file (UTF-8, `.csv`). Open it in any editor. The format is the one the trackfeel
tools use for mouse recordings: lines starting with `# ` are notes, then one line per mouse report.

## Notes (header)

| Line | Meaning |
|---|---|
| `# trackfeel=1` | File type and version |
| `# recorder=winfeel-recorder 1.0` | The program and version that wrote it |
| `# platform=Windows` | Where it was recorded |
| `# units=counts` | Movement is in the mouse's own units (raw counts). A file in another unit, such as a touchpad recording, is refused |
| `# mouse=VID_046D PID_B02A` | Maker and product code of the mouse, or `unknown mouse`. Nothing else about the device is written |
| `# setting=...` | Windows pointer speed slider and whether "Enhance pointer precision" was on |
| `# mouse_speed=...` | The Windows `MouseSpeed` value and its two thresholds |
| `# smooth_x=...`, `# smooth_y=...` | The five points of the Windows pointer curve, or `unknown` |
| `# display_scale=125%` | Scaling of the screen the cursor was on |
| `# display=x,y,width,height,0.000000` | That screen in real pixels (the last number is unused on Windows) |
| `# other=12.3456` | A time at which a different mouse or touchpad moved the cursor. The loader skips moves near these. Written at most every 25 ms |

There is no date, time of day, user name, computer name, Windows version, program name or window title.

## Rows

The column line is `t,fingers,fx_mm,fy_mm,cx,cy`. The names come from the touchpad version of the format; for a
mouse they mean:

| Column | Meaning |
|---|---|
| `t` | Seconds since the first mouse report, 4 decimals |
| `fingers` | Always `1` |
| `fx_mm`, `fy_mm` | Running total of raw mouse counts, left to right and top to bottom (whole numbers) |
| `cx`, `cy` | Where Windows had put the cursor after that report, in screen pixels |

One row is written for every mouse report from the chosen mouse that moved. Reports that carry no movement, reports
that other programs made up (remote desktop, scripts) and reports from tablets that give a position instead of a
movement are never written.

## How a file becomes a curve

Both programs read a file the same way (`mac/CurveFile.swift`, `tools/mouse_gain.py`, `windows/src/Core.cs`):

1. Split the rows into strokes wherever there is a pause of more than 50 ms.
2. Cut each stroke into windows of 4 reports, or longer for slow moves until the mouse has moved 40 counts.
3. For each window: speed = counts moved / time, and gain = cursor pixels moved / counts moved. Skip windows that
   touch a screen edge or fall near an `# other=` time.
4. Multiply each gain by 1920 / screen width, so a recording from any screen compares on the same footing. The Mac
   app then scales again to your Mac's screen width, so a swipe crosses the same share of the screen on both.
5. Group windows into speed ranges (100-200, 200-400, ... counts a second), keep ranges with at least 15 windows,
   and take the middle value of each.
6. Fit the three-term curve macOS uses (`a x + (b x)^2 + (c x)^3` up to a tangent speed, a straight line after it) to
   those middle values, minimising the percentage error. At least three speed ranges from 100 counts a second up are needed.
