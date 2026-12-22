"""Reference reading of a WinFeel Recorder file: cursor pixels per mouse count, by mouse speed.

    python3 tools/mouse_gain.py recording.csv

The Mac app (mac/CurveFile.swift) and the recorder's coverage bar (windows/src/Core.cs) do the same sums;
tests/roundtrip.sh checks they agree. This script is the plainest version: read it to see what the numbers mean.

Rows: t, fingers (always 1), fx, fy (running sum of raw mouse counts), cx, cy (cursor position in screen pixels).
Strokes split at 50 ms pauses. Inside a stroke a window is 4 reports, or longer for slow moves until the mouse has
moved at least 40 counts (with fewer, the cursor's whole-pixel steps are most of what a window sees and the gain
reads high). Per window:
    speed = counts moved / time          (counts per second)
    gain  = cursor pixels / counts moved (pixels per count)
Windows that touch a screen edge, or fall within 50 ms of a move by another pointing device ("# other=" lines), are
skipped. Gains are printed for a 1920-pixel-wide screen: gain x 1920 / screen width.
"""
import bisect, math, statistics, sys

WIN, MIN_COUNTS, PAUSE = 4, 40.0, 0.05
EDGES = [0, 50, 100, 200, 400, 800, 1600, 3200, 6400, 12800, 1e9]


def read(path):
    meta, rows, other = {}, [], []
    with open(path, encoding="utf-8") as f:
        for line in f:
            line = line.rstrip("\n")
            if line.startswith("# other="):
                other.append(float(line[len("# other="):]))
            elif line.startswith("#"):
                k, _, v = line[2:].partition("=")
                meta[k] = v
            elif line and line[0].isdigit():
                t, _, fx, fy, cx, cy = line.split(",")[:6]
                rows.append((float(t), float(fx), float(fy), float(cx), float(cy)))
    return meta, rows, sorted(other)


def windows(meta, rows, other):
    x0, y0, w, h, _ = (float(v) for v in meta["display"].split(","))
    strokes, cur = [], [rows[0]]
    for r in rows[1:]:
        if r[0] - cur[-1][0] > PAUSE:
            strokes.append(cur)
            cur = [r]
        else:
            cur.append(r)
    strokes.append(cur)

    def edge(r):
        return r[3] <= x0 + 1 or r[3] >= x0 + w - 2 or r[4] <= y0 + 1 or r[4] >= y0 + h - 2

    def touched(t0, t1):
        i = bisect.bisect_left(other, t0 - PAUSE)
        return i < len(other) and other[i] <= t1 + PAUSE

    out = []
    for s in strokes:
        i = 0
        while i + WIN < len(s):
            j = i + WIN
            while j < len(s) - 1 and math.hypot(s[j][1] - s[i][1], s[j][2] - s[i][2]) < MIN_COUNTS:
                j += 1
            a, b = s[i], s[j]
            i = j
            dt = b[0] - a[0]
            dc = math.hypot(b[1] - a[1], b[2] - a[2])
            dp = math.hypot(b[3] - a[3], b[4] - a[4])
            if dt <= 0 or dc < 2 or edge(a) or edge(b) or touched(a[0], b[0]):
                continue
            out.append((dc / dt, dp / dc * 1920 / w))
    return out


def bands(ws):
    res = []
    for lo, hi in zip(EDGES, EDGES[1:]):
        inb = [x for x in ws if lo <= x[0] < hi]
        if len(inb) >= 15:   # a speed range needs 15 windows
            res.append((lo, hi, len(inb), statistics.median(x[0] for x in inb), statistics.median(x[1] for x in inb)))
    return res


if __name__ == "__main__":
    meta, rows, other = read(sys.argv[1])
    ws = windows(meta, rows, other)
    gaps = [b[0] - a[0] for a, b in zip(rows, rows[1:]) if 0 < b[0] - a[0] <= PAUSE]
    print(f"rows {len(rows)}  windows {len(ws)}  report rate {1 / statistics.median(gaps):.0f} Hz")
    print(f"{'counts/s':>14} {'windows':>8} {'speed':>8} {'px/count at 1920':>17}")
    for lo, hi, n, sp, g in bands(ws):
        print(f"{lo:>6.0f}-{hi if hi < 1e8 else float('inf'):<7.0f} {n:>8} {sp:>8.0f} {g:>17.4f}")
