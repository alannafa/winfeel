// WinFeel Recorder 1.0: records how Windows moves your cursor for your mouse, for WinFeel on the Mac.
//   WinFeelRecorder.exe                   the guided session (double-click)
//   WinFeelRecorder.exe --selftest        tests that touch no device
//   WinFeelRecorder.exe --simulate f.csv  writes a made-up session of a known curve (for the round-trip test)

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace WinFeelRecorder
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length > 0 && (args[0] == "--selftest" || args[0] == "--simulate" || args[0] == "--version"))
            {
                Native.AttachConsole(-1);
                Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });
                if (args[0] == "--version") { Console.WriteLine("WinFeel Recorder " + RecordingFile.Version); return 0; }
                if (args[0] == "--simulate") return Simulate(args);
                return SelfTest.Run();
            }
            Native.DpiAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new RecorderForm());
            return 0;
        }

        static int Simulate(string[] args)
        {
            string path = args.Length > 1 ? args[1] : null; int width = 1920; double hz = 125; string curve = "windows";
            for (int i = 2; i + 1 < args.Length; i += 2)
            {
                if (args[i] == "--width") width = int.Parse(args[i + 1], CultureInfo.InvariantCulture);
                else if (args[i] == "--hz") hz = double.Parse(args[i + 1], CultureInfo.InvariantCulture);
                else if (args[i] == "--curve") curve = args[i + 1];
            }
            if (path == null) { Console.WriteLine("usage: --simulate <out.csv> [--width 1920] [--hz 125] [--curve windows|flat]"); return 2; }
            int height = (int)Math.Round(width * 9 / 16.0);
            var cap = Sim.Run(curve == "flat" ? new Sim.Gain(Sim.Flat) : new Sim.Gain(Sim.WindowsStyle), width, height, hz, 1);
            var info = new RecordingInfo { Mouse = "simulated mouse", Setting = "simulated", MouseSpeed = "simulated", Scale = "100%", Display = new Rect(0, 0, width, height) };
            File.WriteAllText(path, RecordingFile.Text(cap, info), new UTF8Encoding(false));
            Console.WriteLine("wrote " + cap.Rows.Count + " rows, " + new FileInfo(path).Length / 1024 + " KB, curve " + curve + ", " + width + " px wide, " + hz + " reports/s");
            return 0;
        }
    }

    static class SelfTest
    {
        static int pass, fail;
        static void Check(bool ok, string what) { if (ok) pass++; else fail++; Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what); }

        public static int Run()
        {
            CaptureTests();
            Names();
            AnalysisTests();
            GuideTests();
            RoundTrip();
            Ui();
            Console.WriteLine(pass + "/" + (pass + fail) + " passed");
            return fail == 0 ? 0 : 1;
        }

        static void CaptureTests()
        {
            var c = new Capture { Recording = true };
            var a = new IntPtr(7); var b = new IntPtr(9);
            // Before a mouse is chosen, reports only count toward the choice.
            c.Add(0.01, a, 0, 100, 0, 0, 0); c.Add(0.02, b, 0, 120, 160, 0, 0);
            Check(!c.TryChoose() && c.Rows.Count == 0, "capture: under 300 counts, no mouse is chosen yet");
            c.Add(0.03, b, 0, 100, 0, 0, 0); c.Add(0.04, a, 0, 5, 5, 0, 0);
            Check(c.TryChoose() && c.Device == b, "capture: the mouse that moved most is chosen");
            c.Add(0.05, IntPtr.Zero, 0, 50, 50, 1, 1);
            Check(c.SynthesizedReports == 1 && c.Rows.Count == 0, "capture: synthesized moves (remote desktop, SendInput) are never recorded");
            c.Add(0.06, b, 1, 30000, 30000, 0, 0);
            Check(c.AbsoluteReports == 1 && c.Rows.Count == 0, "capture: absolute moves (tablets) are skipped");
            c.Add(0.07, b, 0, 0, 0, 0, 0);
            Check(c.Rows.Count == 0, "capture: a button-only report writes no row");
            c.Add(0.08, b, 0, 3, -2, 100, 100); c.Add(0.09, b, 0, -1, -4, 101, 99);
            Check(c.Rows.Count == 2 && c.Rows[1].Fx == 2 && c.Rows[1].Fy == -6 && c.Rows[1].Cx == 101, "capture: counts add up");
            c.Add(0.10, a, 0, 4, 4, 0, 0); c.Add(0.11, a, 0, 4, 4, 0, 0); c.Add(0.14, a, 0, 4, 4, 0, 0);
            Check(c.OtherReports == 3 && c.Others.Count == 2 && c.Rows.Count == 2, "capture: another mouse leaves only a time mark, one per 25 ms");
            c.Recording = false; c.Add(0.2, b, 0, 5, 5, 0, 0);
            Check(c.Rows.Count == 2, "capture: nothing is kept while not recording");
        }

        static void Names()
        {
            Check(RecordingFile.MouseId(@"\\?\HID#VID_046D&PID_C08B&MI_00#7&20388dd5&0&0000#{378de44c-56ef-11d1-bc8c-00a0c91e6bf6}") == "VID_046D PID_C08B", "mouse id from a USB path");
            Check(RecordingFile.MouseId(@"\\?\HID#{00001812-0000-1000-8000-00805f9b34fb}_Dev_VID&02046d_PID&b02a_REV&0b05_c4d2a0dd#9&1b0&0&0000#{378de44c}") == "VID_046D PID_B02A", "mouse id from a Bluetooth LE path");
            Check(RecordingFile.MouseId(@"\\?\HID#ELAN06FA&Col01#5&71d168d&0&0000") == "unknown mouse" && RecordingFile.MouseId(null) == "unknown mouse", "no vendor id: unknown mouse, and no part of the path is kept");
            Func<string, byte[]> hex = s => Enumerable.Range(0, s.Length / 2).Select(i => Convert.ToByte(s.Substring(i * 2, 2), 16)).ToArray();
            Check(RecordingFile.SmoothCurve(hex("0000000000000000156E000000000000004001000000000029DC0300000000000000280000000000")) == "0 0.43 1.25 3.86 40", "pointer curve X read from the registry bytes");
            Check(RecordingFile.SmoothCurve(new byte[8]) == "unknown", "pointer curve: wrong length is 'unknown'");
        }

        static void AnalysisTests()
        {
            var d = new Rect(0, 0, 1920, 1080);
            // A stroke of 21 reports, 8 ms apart, 10 counts each, the cursor moving 3 px per report: speed 1250 counts/s, gain 0.3.
            var rows = new List<Row>();
            for (int i = 0; i < 21; i++) rows.Add(new Row { T = i * 0.008, Fx = 10 * i, Fy = 0, Cx = 500 + 3 * i, Cy = 500 });
            var w = Analysis.Windows(rows, new List<double>(), d);
            Check(w.Count == 5 && Math.Abs(w[0].Speed - 1250) < 1e-6 && Math.Abs(w[0].Gain - 0.3) < 1e-9, "analysis: windows of 4 reports give speed and gain (" + w.Count + " windows)");
            var crawl = new List<Row>();
            for (int i = 0; i < 101; i++) crawl.Add(new Row { T = i * 0.008, Fx = 4 * i, Fy = 0, Cx = 500 + i, Cy = 500 });
            var cw = Analysis.Windows(crawl, new List<double>(), d);
            Check(cw.Count == 10 && Math.Abs(cw[0].Speed - 500) < 1e-6 && Math.Abs(cw[0].Gain - 0.25) < 1e-9, "analysis: slow moves make longer windows (40 counts or more); 500 counts/s, 0.25 px per count (" + cw.Count + " windows)");
            var wide = Analysis.Windows(rows, new List<double>(), new Rect(0, 0, 3840, 2160));
            Check(Math.Abs(wide[0].Gain - 0.15) < 1e-9, "analysis: gain is scaled to a 1920-pixel screen (3840 wide: half)");
            Check(Analysis.Windows(rows, new List<double> { 0.05 }, d).Count == 1, "analysis: windows within 50 ms of another device's move are skipped, later ones kept");
            var edge = rows.Select(r => { var x = r; x.Cx = 0; return x; }).ToList();
            Check(Analysis.Windows(edge, new List<double>(), d).Count == 0, "analysis: windows at the screen edge are skipped");
            var gap = rows.Take(10).Concat(rows.Skip(10).Select(r => { var x = r; x.T += 0.2; return x; })).ToList();
            Check(Analysis.Strokes(gap).Count == 2, "analysis: a 50 ms pause splits the stroke");
            var slow = rows.Select(r => { var x = r; x.Fx = r.Fx / 200; return x; }).ToList();
            Check(Analysis.Windows(slow, new List<double>(), d).Count == 0, "analysis: windows under 2 counts are skipped");
            Check(Math.Abs(Analysis.ReportHz(rows) - 125) < 1e-6, "analysis: report rate from the median gap");
            Check(Analysis.Band(1250) == 5 && Analysis.Band(12800) == 9 && Analysis.Band(5e6) == 9 && Analysis.Band(10) == 0, "analysis: speed bands as in mouse_gain.py");
        }

        static void GuideTests()
        {
            var g = new Guide();
            Check(g.Phase == Phase.Intro && g.Steps.Count == 4 && g.Steps.Sum(s => s.Seconds) == 60, "guide: four parts, 60 seconds");
            g.Begin(0);
            g.Cap.Add(0.1, new IntPtr(5), 0, 400, 0, 0, 0);
            Check(g.Tick(0.2) && g.Phase == Phase.Step && g.StepIndex == 0 && g.Cap.Recording, "guide: the first mouse to move starts part 1");
            Check(!g.Tick(10) && g.StepIndex == 0 && g.Tick(15.3) && g.StepIndex == 1, "guide: each part lasts 15 seconds");
            Check(g.Next(16) && g.StepIndex == 2 && g.Next(17) && g.StepIndex == 3, "guide: skip moves on");
            Check(g.Next(18) && g.Phase == Phase.Review && !g.Cap.Recording, "guide: after the last part, review, and recording stops");
            g.More(20);
            Check(g.Phase == Phase.Step && g.Cap.Recording && g.Steps.Count == 5 && g.Tick(35.1) && g.Phase == Phase.Review, "guide: 15 more seconds, then review again");
        }

        static string Table(List<Analysis.Window> w, Sim.Gain truth, double widthRatio, out double worst)
        {
            worst = 0; var sb = new StringBuilder();
            sb.Append("      counts/s  windows  measured/true (median)\n");
            for (int b = 2; b <= 8; b++)
            {
                var r = w.Where(x => Analysis.Band(x.Speed) == b).Select(x => x.Gain / (truth(x.Speed) * widthRatio)).ToList();
                if (r.Count < Analysis.MinPerBand) { sb.Append(string.Format("      {0,5}-{1,-6} {2,5}   (too few)\n", Analysis.Edges[b], Analysis.Edges[b + 1], r.Count)); continue; }
                double m = Analysis.Median(r); if (b >= 3) worst = Math.Max(worst, Math.Abs(m - 1));
                sb.Append(string.Format(CultureInfo.InvariantCulture, "      {0,5}-{1,-6} {2,5}   {3:F3}\n", Analysis.Edges[b], Analysis.Edges[b + 1], r.Count, m));
            }
            return sb.ToString();
        }

        static void RoundTrip()
        {
            foreach (int width in new[] { 1920, 2560 })
            {
                var cap = Sim.Run(Sim.WindowsStyle, width, (int)Math.Round(width * 9 / 16.0), 125, 1);
                var info = new RecordingInfo { Mouse = "simulated mouse", Display = new Rect(0, 0, width, (int)Math.Round(width * 9 / 16.0)) };
                string text = RecordingFile.Text(cap, info);
                Check(text.StartsWith("# trackfeel=1\n") && text.Contains("\nt,fingers,fx_mm,fy_mm,cx,cy\n"), "file: header and column line (" + width + " px wide)");
                // Read the file back with the analysis, the way the Mac app does.
                var rows = new List<Row>();
                foreach (var line in text.Split('\n'))
                {
                    if (line.Length == 0 || !char.IsDigit(line[0]) || line.StartsWith("t,")) continue;
                    var p = line.Split(',');
                    rows.Add(new Row { T = double.Parse(p[0], CultureInfo.InvariantCulture), Fx = double.Parse(p[2], CultureInfo.InvariantCulture), Fy = double.Parse(p[3], CultureInfo.InvariantCulture), Cx = int.Parse(p[4]), Cy = int.Parse(p[5]) });
                }
                Check(rows.Count == cap.Rows.Count, "file: every row reads back (" + rows.Count + " rows, " + text.Length / 1024 + " KB)");
                var w = Analysis.Windows(rows, new List<double>(), info.Display);
                double worst; string table = Table(w, Sim.WindowsStyle, 1920.0 / width, out worst);
                Console.Write(table);
                Check(worst < 0.10, string.Format(CultureInfo.InvariantCulture, "round trip, {0} px wide: every range from 200 counts/s up within 10% of the known curve (worst {1:P1}); scaling to 1920 px works", width, worst));
                Check(Analysis.Enough(Analysis.Coverage(w), 30), "coverage: all seven speed ranges have 30 or more windows");
            }
            // The file holds nothing that names the person or the computer.
            var c2 = Sim.Run(Sim.WindowsStyle, 1920, 1080, 125, 1);
            string t2 = RecordingFile.Text(c2, new RecordingInfo { Mouse = "VID_046D PID_B02A", Setting = "mouse_sensitivity:10,enhance_pointer_precision:on", Display = new Rect(0, 0, 1920, 1080) });
            bool leaks = false;
            foreach (string s in new[] { Environment.UserName, Environment.MachineName, Environment.UserDomainName }) if (!string.IsNullOrEmpty(s) && s.Length >= 3 && t2.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0) leaks = true;
            Check(!leaks, "file: no user name, computer name or domain in the text");
            var keys = t2.Split('\n').Where(l => l.StartsWith("# ")).Select(l => l.Substring(2).Split('=')[0]).Distinct().OrderBy(k => k).ToArray();
            string allowed = "display,display_scale,mouse,mouse_speed,other,platform,recorder,setting,smooth_x,smooth_y,trackfeel,units";
            Check(keys.All(k => allowed.Split(',').Contains(k)), "file: header keys are only " + allowed + " (found " + string.Join(",", keys) + ")");
        }

        static void Ui()
        {
            // Builds the window without showing it; an SSH session has no desktop, so a failure there is a skip, not a fail.
            try
            {
                using (var f = new RecorderForm()) { var h = f.Handle; Check(f.Text == "WinFeel Recorder" && h != IntPtr.Zero, "window builds"); }
            }
            catch (Exception e) { Console.WriteLine("  skip window build (no desktop here): " + e.GetType().Name); }
        }
    }
}
