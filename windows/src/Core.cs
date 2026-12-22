// WinFeel Recorder: the parts that touch no hardware (all self-tested).
//
// What this program reads: the raw movement counts of one mouse, and where Windows puts the cursor after each
// move. Nothing else: no keys, no clicks, no window titles, no program names, no user or computer name.
// Everything stays in memory until you press Save. The file format is in docs/FILE_FORMAT.md.
//
// Written for the in-box C# 5 compiler (csc.exe in C:\Windows\Microsoft.NET), so no newer syntax here.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace WinFeelRecorder
{
    public struct Row { public double T, Fx, Fy; public int Cx, Cy; }

    public struct Rect
    {
        public int X, Y, W, H;
        public Rect(int x, int y, int w, int h) { X = x; Y = y; W = w; H = h; }
    }

    /// One mouse's raw reports become rows. Reports from other devices only leave a time mark (so the analysis skips
    /// the moments a second pointing device moved the cursor). Synthesized moves (remote desktop, SendInput) and
    /// absolute moves (tablets) are never recorded.
    public class Capture
    {
        public const double PickCounts = 300;     // counts a mouse must move to be picked as "the" mouse
        public const int MaxRows = 400000;        // about 40 minutes at 1000 reports a second: a safety limit
        public IntPtr Device = IntPtr.Zero;       // the chosen mouse; zero until chosen
        public bool Recording;                    // rows are kept only while true
        public readonly List<Row> Rows = new List<Row>();
        public readonly List<double> Others = new List<double>();
        public int OtherReports, AbsoluteReports, SynthesizedReports;
        readonly Dictionary<long, double> moved = new Dictionary<long, double>();
        double sx, sy, lastOther = -1;

        public void Add(double t, IntPtr device, ushort flags, int dx, int dy, int cx, int cy)
        {
            if (device == IntPtr.Zero) { SynthesizedReports++; return; }
            if ((flags & 1) != 0) { AbsoluteReports++; return; }                  // MOUSE_MOVE_ABSOLUTE
            if (dx == 0 && dy == 0) return;                                       // button-only report
            if (Device == IntPtr.Zero)
            {
                long k = device.ToInt64(); double m;
                moved.TryGetValue(k, out m);
                moved[k] = m + Math.Sqrt((double)dx * dx + (double)dy * dy);
                return;
            }
            if (device != Device)
            {
                OtherReports++;
                if (Recording && t - lastOther >= 0.025) { Others.Add(t); lastOther = t; }
                return;
            }
            if (!Recording) return;
            sx += dx; sy += dy;
            if (Rows.Count < MaxRows) Rows.Add(new Row { T = t, Fx = sx, Fy = sy, Cx = cx, Cy = cy });
        }

        /// The mouse that moved most so far; chosen once it has moved PickCounts.
        public bool TryChoose()
        {
            if (Device != IntPtr.Zero) return true;
            if (moved.Count == 0) return false;
            var best = moved.OrderByDescending(kv => kv.Value).First();
            if (best.Value < PickCounts) return false;
            Device = new IntPtr(best.Key);
            return true;
        }
    }

    /// The numbers the analysis uses, the same as mouse_gain.py: strokes split at 50 ms gaps, windows of 4 reports,
    /// speed = counts per second, gain = cursor pixels per count. Gains are scaled to a 1920-pixel-wide screen
    /// (gain x 1920 / screen width), so a recording from any screen compares on the same footing.
    public static class Analysis
    {
        public const int Win = 4;
        public const double MinCounts = 40;
        static double Dist(Row a, Row b) { return Math.Sqrt((b.Fx - a.Fx) * (b.Fx - a.Fx) + (b.Fy - a.Fy) * (b.Fy - a.Fy)); }
        public const double Gap = 0.05, ReferenceWidth = 1920;
        public static readonly double[] Edges = { 0, 50, 100, 200, 400, 800, 1600, 3200, 6400, 12800, 1e9 };
        public const int MinPerBand = 15;           // mouse_gain.py's floor

        public struct Window { public double Speed, Gain; }

        public static int Band(double speed)
        {
            for (int i = 0; i < Edges.Length - 1; i++) if (speed >= Edges[i] && speed < Edges[i + 1]) return i;
            return Edges.Length - 2;
        }

        static bool Edge(Row r, Rect d)
        {
            return r.Cx <= d.X + 1 || r.Cx >= d.X + d.W - 2 || r.Cy <= d.Y + 1 || r.Cy >= d.Y + d.H - 2;
        }

        static bool Touched(List<double> others, double t0, double t1)
        {
            int lo = 0, hi = others.Count;
            while (lo < hi) { int m = (lo + hi) / 2; if (others[m] < t0 - Gap) lo = m + 1; else hi = m; }
            return lo < others.Count && others[lo] <= t1 + Gap;
        }

        public static List<Row[]> Strokes(IList<Row> rows)
        {
            var strokes = new List<Row[]>(); var cur = new List<Row>();
            foreach (var r in rows)
            {
                if (cur.Count > 0 && r.T - cur[cur.Count - 1].T > Gap) { strokes.Add(cur.ToArray()); cur.Clear(); }
                cur.Add(r);
            }
            if (cur.Count > 0) strokes.Add(cur.ToArray());
            return strokes;
        }

        public static List<Window> Windows(IList<Row> rows, List<double> others, Rect display)
        {
            var list = new List<Window>(); var sorted = others.OrderBy(x => x).ToList();
            foreach (var s in Strokes(rows))
                for (int i = 0; i + Win < s.Length; )
                {
                    // 4 reports, or more for slow moves until the mouse has moved MinCounts: with fewer, the cursor's
                    // whole-pixel steps are most of what a window sees and the gain reads high.
                    int j = i + Win;
                    while (j < s.Length - 1 && Dist(s[i], s[j]) < MinCounts) j++;
                    Row a = s[i], b = s[j];
                    i = j;
                    double dt = b.T - a.T;
                    double dc = Math.Sqrt((b.Fx - a.Fx) * (b.Fx - a.Fx) + (b.Fy - a.Fy) * (b.Fy - a.Fy));
                    double dp = Math.Sqrt((double)(b.Cx - a.Cx) * (b.Cx - a.Cx) + (double)(b.Cy - a.Cy) * (b.Cy - a.Cy));
                    if (dt <= 0 || dc < 2 || Edge(a, display) || Edge(b, display) || Touched(sorted, a.T, b.T)) continue;
                    list.Add(new Window { Speed = dc / dt, Gain = dp / dc * ReferenceWidth / display.W });
                }
            return list;
        }

        /// How many windows each speed band has.
        public static int[] Coverage(List<Window> w)
        {
            var c = new int[Edges.Length - 1];
            foreach (var x in w) c[Band(x.Speed)]++;
            return c;
        }

        /// Report rate inside strokes, from the median gap between reports.
        public static double ReportHz(IList<Row> rows)
        {
            var gaps = new List<double>();
            for (int i = 1; i < rows.Count; i++) { double g = rows[i].T - rows[i - 1].T; if (g > 0 && g <= Gap) gaps.Add(g); }
            if (gaps.Count == 0) return 0;
            gaps.Sort();
            return 1 / gaps[gaps.Count / 2];
        }

        public static double Median(List<double> v)
        {
            var s = v.OrderBy(x => x).ToList();
            return s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
        }

        /// Bands 100 counts/s and up, the ones the guided session asks for.
        public static bool Enough(int[] coverage, int want)
        {
            for (int i = 2; i <= 8; i++) if (coverage[i] < want) return false;
            return true;
        }
    }

    /// What goes into the file besides the moves: mouse settings only. Deliberately no machine name, user name,
    /// Windows build, program names, window titles or time of day.
    public class RecordingInfo
    {
        public string Mouse = "unknown mouse";
        public string Setting = "unknown", MouseSpeed = "unknown", SmoothX = "unknown", SmoothY = "unknown", Scale = "unknown";
        public Rect Display;
    }

    public static class RecordingFile
    {
        public const string Columns = "t,fingers,fx_mm,fy_mm,cx,cy";
        public const string Version = "1.0";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// "VID_046D PID_B02A" from a device path, USB or Bluetooth LE; nothing else from the path (it holds a per-device id).
        public static string MouseId(string path)
        {
            if (path == null) return "unknown mouse";
            Match m = Regex.Match(path, @"VID_([0-9A-Fa-f]{4})&PID_([0-9A-Fa-f]{4})");
            if (!m.Success) m = Regex.Match(path, @"VID&0[12]([0-9A-Fa-f]{4})_PID&([0-9A-Fa-f]{4})");
            return m.Success ? "VID_" + m.Groups[1].Value.ToUpperInvariant() + " PID_" + m.Groups[2].Value.ToUpperInvariant() : "unknown mouse";
        }

        public static string Text(Capture c, RecordingInfo env)
        {
            var sb = new StringBuilder();
            sb.Append("# trackfeel=1\n");
            sb.Append("# recorder=winfeel-recorder " + Version + "\n");
            sb.Append("# platform=Windows\n");
            sb.Append("# units=counts\n");
            sb.Append("# mouse=" + env.Mouse + "\n");
            sb.Append("# setting=" + env.Setting + "\n");
            sb.Append("# mouse_speed=" + env.MouseSpeed + "\n");
            sb.Append("# smooth_x=" + env.SmoothX + "\n");
            sb.Append("# smooth_y=" + env.SmoothY + "\n");
            sb.Append("# display_scale=" + env.Scale + "\n");
            sb.Append(string.Format(Inv, "# display={0:F2},{1:F2},{2:F2},{3:F2},{4:F6}\n", env.Display.X, env.Display.Y, env.Display.W, env.Display.H, 0.0));
            foreach (double t in c.Others) sb.Append(string.Format(Inv, "# other={0:F4}\n", t));
            sb.Append(Columns + "\n");
            foreach (Row r in c.Rows)
                sb.Append(string.Format(Inv, "{0:F4},1,{1:F0},{2:F0},{3},{4}\n", r.T, r.Fx, r.Fy, r.Cx, r.Cy));
            return sb.ToString();
        }

        /// SmoothMouseXCurve / YCurve: five 16.16 fixed-point values, each in an 8-byte slot.
        public static string SmoothCurve(byte[] b)
        {
            if (b == null || b.Length != 40) return "unknown";
            return string.Join(" ", Enumerable.Range(0, 5).Select(i => (BitConverter.ToInt64(b, i * 8) / 65536.0).ToString("0.####", Inv)).ToArray());
        }
    }

    /// The guided session: a short list of things to do with the mouse, each for a fixed time.
    public class Step
    {
        public string Title, Text; public double Seconds;
        public Step(string title, string text, double seconds) { Title = title; Text = text; Seconds = seconds; }
    }

    public enum Phase { Intro, Pick, Step, Review }

    public class Guide
    {
        public static Step[] Default()
        {
            return new[] {
                new Step("Slow", "Drift the cursor slowly from side to side, like lining up a small button.", 15),
                new Step("Normal", "Move the way you do every day: point at things, small and medium moves.", 15),
                new Step("Quick", "Sweep quickly from one side of the screen to the other and back.", 15),
                new Step("Flicks", "Quick, hard flicks across the screen, then stop. This is the hardest part to get right.", 15),
            };
        }
        public Phase Phase = Phase.Intro;
        public int StepIndex;
        public double PhaseStart;
        public Capture Cap = new Capture();
        public List<Step> Steps = new List<Step>(Default());
        public Rect Display; public bool DisplayKnown;

        public Step Current { get { return Phase == Phase.Step ? Steps[StepIndex] : null; } }
        public double Elapsed(double now) { return now - PhaseStart; }
        public double Left(double now) { return Current == null ? 0 : Math.Max(0, Current.Seconds - (now - PhaseStart)); }

        public void Begin(double now) { Phase = Phase.Pick; PhaseStart = now; Cap.Recording = false; }

        /// Called about ten times a second. Returns true when the phase changed.
        public bool Tick(double now)
        {
            if (Phase == Phase.Pick && Cap.TryChoose()) { Phase = Phase.Step; StepIndex = 0; PhaseStart = now; Cap.Recording = true; return true; }
            if (Phase == Phase.Step && now - PhaseStart >= Steps[StepIndex].Seconds) return Next(now);
            return false;
        }

        public bool Next(double now)
        {
            if (Phase != Phase.Step) return false;
            if (StepIndex + 1 < Steps.Count) { StepIndex++; PhaseStart = now; }
            else { Phase = Phase.Review; PhaseStart = now; Cap.Recording = false; }
            return true;
        }

        /// From the review screen: fifteen more seconds of mixed moves.
        public void More(double now)
        {
            Steps.Add(new Step("More", "Mix it up: slow drifts, normal moves, quick sweeps and flicks. Keep off the screen edges.", 15));
            Phase = Phase.Step; StepIndex = Steps.Count - 1; PhaseStart = now; Cap.Recording = true;
        }
    }
}
