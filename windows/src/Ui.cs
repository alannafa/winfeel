// The window. All the decisions live in Core.cs (Guide, Capture); this only draws them and passes mouse reports in.

using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace WinFeelRecorder
{
    class RecorderForm : Form
    {
        readonly Guide guide = new Guide();
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly uint headerSize = (uint)(8 + 2 * IntPtr.Size);
        readonly Label title = new Label(), body = new Label(), status = new Label(), privacy = new Label();
        readonly ProgressBar bar = new ProgressBar();
        readonly Button main = new Button(), second = new Button(), third = new Button();
        readonly Timer timer = new Timer();
        readonly RecordingInfo info = new RecordingInfo();
        string savedTo;
        int[] coverage = new int[Analysis.Edges.Length - 1];
        double lastCoverage;

        static readonly Color Back = Color.FromArgb(14, 16, 20), Fore = Color.FromArgb(235, 236, 240), Dim = Color.FromArgb(150, 154, 166), Amber = Color.FromArgb(229, 168, 35);

        double Now { get { return clock.Elapsed.TotalSeconds; } }

        public RecorderForm()
        {
            Text = "WinFeel Recorder";
            ClientSize = new Size(600, 400);
            FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Back; ForeColor = Fore; Font = new Font("Segoe UI", 10f);

            title.SetBounds(28, 22, 544, 40); title.Font = new Font("Segoe UI Semibold", 18f); title.ForeColor = Amber;
            body.SetBounds(28, 74, 544, 130); body.Font = new Font("Segoe UI", 11.5f);
            bar.SetBounds(28, 214, 544, 14); bar.Style = ProgressBarStyle.Continuous; bar.Visible = false;
            status.SetBounds(28, 240, 544, 56); status.ForeColor = Dim;
            main.SetBounds(28, 306, 170, 40); second.SetBounds(210, 306, 190, 40); third.SetBounds(412, 306, 160, 40);
            foreach (var b in new[] { main, second, third }) { b.FlatStyle = FlatStyle.Flat; b.ForeColor = Fore; b.BackColor = Color.FromArgb(36, 40, 50); b.FlatAppearance.BorderColor = Color.FromArgb(70, 76, 92); b.Font = new Font("Segoe UI", 10.5f); }
            main.BackColor = Amber; main.ForeColor = Color.Black; main.FlatAppearance.BorderColor = Amber;
            privacy.SetBounds(28, 356, 544, 36); privacy.ForeColor = Dim; privacy.Font = new Font("Segoe UI", 8.75f);
            privacy.Text = "Records only how far the mouse moved and where the cursor went. No keys, clicks, windows, programs or names. "
                         + "Sends nothing anywhere. Nothing is saved until you press Save.";
            Controls.AddRange(new Control[] { title, body, bar, status, main, second, third, privacy });
            main.Click += delegate { OnMain(); };
            second.Click += delegate { OnSecond(); };
            third.Click += delegate { OnThird(); };
            timer.Interval = 100; timer.Tick += delegate { OnTick(); };
            ShowPhase(Phase.Intro);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            var rid = new[] { new Native.RAWINPUTDEVICE { UsagePage = 0x01, Usage = 0x02, Flags = Native.RIDEV_INPUTSINK, Target = Handle } };
            if (!Native.RegisterRawInputDevices(rid, 1, (uint)Marshal.SizeOf(typeof(Native.RAWINPUTDEVICE))))
                MessageBox.Show("Windows would not let this program read mouse movement (error " + Marshal.GetLastWin32Error() + ").", "WinFeel Recorder");
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_INPUT) OnInput(m.LParam);
            base.WndProc(ref m);
        }

        void OnInput(IntPtr raw)
        {
            Native.POINT cursor; Native.GetCursorPos(out cursor);
            double t = Now;
            uint size = 0;
            Native.GetRawInputData(raw, Native.RID_INPUT, IntPtr.Zero, ref size, headerSize);
            if (size == 0) return;
            IntPtr buf = Marshal.AllocHGlobal((int)size);
            try
            {
                if (Native.GetRawInputData(raw, Native.RID_INPUT, buf, ref size, headerSize) != size) return;
                if (Marshal.ReadInt32(buf, 0) != Native.RIM_TYPEMOUSE) return;
                // RAWMOUSE after the header: usFlags at 0, lLastX at 12, lLastY at 16.
                guide.Cap.Add(t, Marshal.ReadIntPtr(buf, 8), (ushort)Marshal.ReadInt16(buf, (int)headerSize),
                              Marshal.ReadInt32(buf, (int)headerSize + 12), Marshal.ReadInt32(buf, (int)headerSize + 16), cursor.X, cursor.Y);
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        void OnTick()
        {
            bool changed = guide.Tick(Now);
            if (changed && guide.Phase == Phase.Step && !guide.DisplayKnown) StartRecording();
            if (changed) ShowPhase(guide.Phase);
            if (guide.Phase == Phase.Step)
            {
                var s = guide.Current;
                bar.Value = (int)Math.Max(0, Math.Min(100, 100 * guide.Elapsed(Now) / s.Seconds));
                if (Now - lastCoverage > 1) { lastCoverage = Now; Recount(); }
                status.Text = StatusText(string.Format("{0:0} seconds left. ", guide.Left(Now)));
            }
            else if (guide.Phase == Phase.Pick) status.Text = "Waiting for a mouse to move...";
        }

        void StartRecording()
        {
            Rect r; string scale;
            if (Native.CursorScreen(out r, out scale)) { guide.Display = r; info.Scale = scale; guide.DisplayKnown = true; }
            else { guide.Display = new Rect(0, 0, 1920, 1080); guide.DisplayKnown = true; }
            var mice = Native.Mice();
            var chosen = mice.Where(k => k.Key == guide.Cap.Device).Select(k => k.Value).FirstOrDefault();
            info.Mouse = RecordingFile.MouseId(chosen);
            Native.PointerSettings(info);
        }

        void Recount()
        {
            if (!guide.DisplayKnown) return;
            coverage = Analysis.Coverage(Analysis.Windows(guide.Cap.Rows, guide.Cap.Others, guide.Display));
        }

        static readonly string[] BandNames = { "100-200", "200-400", "400-800", "800-1600", "1600-3200", "3200-6400", "6400-12800" };
        string StatusText(string lead)
        {
            var sb = new StringBuilder(lead + guide.Cap.Rows.Count + " moves recorded.\nSpeeds covered (counts per second): ");
            for (int i = 2; i <= 8; i++) sb.Append(coverage[i] >= 30 ? "\u25A0" : coverage[i] >= Analysis.MinPerBand ? "\u25A3" : "\u25A1");
            sb.Append("  (slow \u2192 fast)");
            return sb.ToString();
        }

        void ShowPhase(Phase p)
        {
            third.Visible = second.Visible = false; bar.Visible = false;
            switch (p)
            {
                case Phase.Intro:
                    title.Text = "Record how your mouse feels on Windows";
                    body.Text = "Takes about a minute and a half. You move the mouse in four ways, 15 seconds each: slow, normal, quick and flicks.\n\n"
                              + "The program writes down how far the mouse moved and where Windows put the cursor, as plain numbers. "
                              + "Then you save one small file and open it in WinFeel on your Mac.";
                    status.Text = ""; main.Text = "Start"; break;
                case Phase.Pick:
                    title.Text = "Which mouse?";
                    body.Text = "Move the mouse you want to measure. Use the one you play with, on the surface you play on.\n\nIf you use a touchpad too, leave it alone.";
                    main.Text = "Cancel"; break;
                case Phase.Step:
                    var s = guide.Current;
                    title.Text = "Part " + (guide.StepIndex + 1) + " of " + guide.Steps.Count + ": " + s.Title;
                    body.Text = s.Text + "\n\nStay away from the screen edges. Mixed speeds are fine; just keep moving.";
                    bar.Visible = true; second.Visible = true; second.Text = "Skip this part"; main.Text = "Cancel"; break;
                case Phase.Review:
                    Recount();
                    title.Text = "Done";
                    body.Text = ReviewText();
                    status.Text = StatusText("");
                    main.Text = "Save..."; second.Visible = true; second.Text = "Record 15 more seconds"; third.Visible = true; third.Text = "Close"; break;
            }
        }

        string ReviewText()
        {
            int ok = 0; for (int i = 2; i <= 8; i++) if (coverage[i] >= Analysis.MinPerBand) ok++;
            var sb = new StringBuilder(guide.Cap.Rows.Count + " moves, " + ok + " of 7 speed ranges covered.\n\n");
            if (guide.Cap.Rows.Count < 500) sb.Append("That is very little. Record more before saving.");
            else if (ok == 7) sb.Append("That covers every speed range. Save the file and take it to your Mac.");
            else sb.Append("Missing ranges are left out of the curve; WinFeel carries the curve on past the fastest range you recorded. "
                         + "For a better fit, record 15 more seconds with the missing speeds (empty boxes below).");
            if (savedTo != null) sb.Append("\n\nSaved: " + savedTo);
            return sb.ToString();
        }

        void OnMain()
        {
            switch (guide.Phase)
            {
                case Phase.Intro: guide.Begin(Now); timer.Start(); ShowPhase(Phase.Pick); break;
                case Phase.Pick: case Phase.Step: Close(); break;
                case Phase.Review: Save(); break;
            }
        }
        void OnSecond()
        {
            if (guide.Phase == Phase.Step) { guide.Next(Now); ShowPhase(guide.Phase); }
            else if (guide.Phase == Phase.Review) { savedTo = null; guide.More(Now); ShowPhase(Phase.Step); }
        }
        void OnThird() { Close(); }

        void Save()
        {
            using (var d = new SaveFileDialog())
            {
                d.Title = "Save your Windows mouse recording";
                d.Filter = "Recording (*.csv)|*.csv";
                d.FileName = "winfeel-windows-mouse.csv";
                d.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (d.ShowDialog(this) != DialogResult.OK) return;
                info.Display = guide.Display;
                File.WriteAllText(d.FileName, RecordingFile.Text(guide.Cap, info), new UTF8Encoding(false));
                savedTo = d.FileName + " (" + (new FileInfo(d.FileName).Length / 1024) + " KB)";
                body.Text = ReviewText();
            }
        }
    }
}
