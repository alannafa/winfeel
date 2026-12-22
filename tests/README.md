# Tests

- `zsh tests/roundtrip.sh` runs the Mac self-test, then loads each recording in `data/` and compares the loaded curve
  with the known curve that was played, then checks that `tools/mouse_gain.py` reads the same numbers as the Mac code.
- `WinFeelRecorder.exe --selftest` (Windows) runs 39 checks on the recorder: choosing a mouse, ignoring made-up
  moves, reading Bluetooth and USB ids, the guided session, the file contents and the same round trip on its own side.

The files in `data/` were written by the recorder's own file-writer, from `WinFeelRecorder.exe --simulate`:

| File | Known curve | Screen |
|---|---|---|
| `sim-windows-1920.csv` | A Windows-style pointer table (`windows/src/Sim.cs`) | 1920 wide |
| `sim-windows-2560.csv` | The same | 2560 wide |
| `sim-flat-1920.csv` | 0.25 pixels per count at every speed | 1920 wide |

To make them again on Windows: `WinFeelRecorder.exe --simulate out.csv [--width 2560] [--curve flat]`. The output goes
to the console only if the program was started from a console. Nothing is recorded from a real mouse in these files.
