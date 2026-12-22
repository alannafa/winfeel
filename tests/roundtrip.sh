#!/bin/zsh
# Round-trip test: a known pointer curve is "recorded" (tests/data/*.csv are files the Windows recorder wrote from a
# simulated session of that curve), loaded the way the Mac app loads it, and the loaded curve is compared with the
# known one. Also checks the Python reference and the Mac code read the same numbers from the same file.
#
#   zsh tests/roundtrip.sh              builds a test copy of the Mac code (no app, no mouse touched) and runs everything
#
# To regenerate the files (needs Windows): WinFeelRecorder.exe --simulate sim-windows-1920.csv  (see tests/README.md)
set -e
HERE="${0:A:h}"; ROOT="${HERE:h}"; T=$(mktemp -d "${TMPDIR:-/tmp}/winfeel-test.XXXXXX"); trap 'rm -rf "$T"' EXIT
swiftc -O -parse-as-library "$ROOT/mac/WinFeel.swift" "$ROOT/mac/CurveFile.swift" "$ROOT/mac/CurveFileChecks.swift" -o "$T/wf" 2>&1 | head -20
echo "== Mac self-test"; "$T/wf" --selftest
ok=1
for pair in windows-1920:windows windows-2560:windows flat-1920:flat; do
  f="$HERE/data/sim-${pair%%:*}.csv"
  echo; echo "== $f:t:t  (known curve: ${pair##*:})" | sed "s|$HERE/||; s|:t:t||"
  "$T/wf" --fit "$f" --truth "${pair##*:}" > "$T/out.txt" || ok=0
  sed -n '1,/^fit /p' "$T/out.txt" | sed '$d'; sed -n '/^counts\/s   known/,$p' "$T/out.txt"
  # the Python reference must give the same measured gains as the Mac code (3 decimals)
  python3 -I "$ROOT/tools/mouse_gain.py" "$f" > "$T/py.txt"
  python3 -I - "$T/out.txt" "$T/py.txt" <<'PY' || ok=0
import re, sys
mac = {}
for l in open(sys.argv[1]):
    m = re.match(r"(\d+)(?:-\d+|\+)\s+(\d+)\s+([\d.]+)\s+[\d.]+$", l.strip())
    if m: mac[int(m.group(1))] = (int(m.group(2)), float(m.group(3)))
py = {}
for l in open(sys.argv[2]):
    m = re.match(r"\s*(\d+)-\S+\s+(\d+)\s+\d+\s+([\d.]+)$", l)
    if m and int(m.group(1)) >= 100: py[int(m.group(1))] = (int(m.group(2)), float(m.group(3)))
bad = [k for k in py if k not in mac or mac[k][0] != py[k][0] or abs(mac[k][1] - py[k][1]) > 0.0006]
print("Python reference and Mac code agree on every speed range" if not bad and mac and py else f"DISAGREE in {bad}")
sys.exit(1 if bad or not mac else 0)
PY
done
echo; [ $ok = 1 ] && echo "ALL ROUND-TRIP CHECKS PASSED" || { echo "ROUND-TRIP CHECK FAILED"; exit 1; }
