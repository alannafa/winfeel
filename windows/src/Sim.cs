// A stand-in for a real session, for tests only: it plays a known Windows-style pointer curve against the same
// Capture and RecordingFile code the real recorder uses, and writes the file a real session would write.
// `WinFeelRecorder.exe --simulate out.csv [--width 1920]` writes one. No device is touched.

using System;
using System.Collections.Generic;

namespace WinFeelRecorder
{
    public static class Sim
    {
        /// Pixels the cursor moves per mouse count at a hand speed (counts per second), at the screen's own pixels.
        public delegate double Gain(double countsPerSecond);

        // The shape of Windows's "enhance pointer precision": a piecewise-linear table (the SmoothMouseXCurve /
        // SmoothMouseYCurve of a stock Windows install, read from a real machine), pointer speed Y at mouse speed X.
        // Gain is Y / X, times a scale that puts it near what a 1920-wide screen shows (0.17 px per count when slow).
        // This is not the shape the Mac app fits (a smooth polynomial), so a test against it measures the real error.
        static readonly double[] X = { 0, 0.43, 1.25, 3.86, 40 };           // counts per millisecond
        static readonly double[] Y = { 0, 1.0703, 4.1406, 18.9844, 443.75 };
        public const double Scale = 0.0687;

        public static double WindowsStyle(double cps)
        {
            double x = Math.Max(cps / 1000.0, 1e-6);
            int i = 1; while (i < X.Length - 1 && x > X[i]) i++;
            double y = Y[i - 1] + (x - X[i - 1]) / (X[i] - X[i - 1]) * (Y[i] - Y[i - 1]);
            return y / x * Scale;
        }
        public static double Flat(double cps) { return 0.25; }

        /// Back-and-forth sweeps at peak speeds from 100 to 16000 counts/s, in a few directions; a mouse reporting
        /// `hz` times a second; Windows's whole-pixel cursor (the fraction carries to the next move).
        public static Capture Run(Gain gain, int screenW, int screenH, double hz, int seed)
        {
            var cap = new Capture { Device = new IntPtr(77), Recording = true };
            var rng = new Random(seed);
            double[] peaks = { 100, 160, 250, 400, 630, 1000, 1600, 2500, 4000, 6300, 10000, 16000 };
            double[] angles = { 0, 0.35, 0.8 };
            double t = 0, px = screenW / 2.0, py = screenH / 2.0;
            int cx = (int)px, cy = (int)py, lastX = 0, lastY = 0, a = 0;
            double ux = 0, uy = 0;                      // ideal position in counts
            double dtNominal = 1 / hz;
            foreach (double vp in peaks)
            {
                double f = Math.Max(0.5, vp * gain(vp) / (2 * Math.PI * 400));       // sweeps stay within about 400 px
                double len = (vp >= 4000 ? 8 : 3) / f;                              // three periods; more at the fast end, where real hands give few
                double dirX = Math.Cos(angles[a % angles.Length]), dirY = Math.Sin(angles[a % angles.Length]); a++;
                double start = t, amp = vp / (2 * Math.PI * f);
                while (t - start < len)
                {
                    t += dtNominal + (rng.NextDouble() - 0.5) * 0.0004;
                    double s = amp * Math.Sin(2 * Math.PI * f * (t - start));
                    ux = s * dirX; uy = s * dirY;
                    int nx = (int)Math.Round(ux), ny = (int)Math.Round(uy);
                    int dx = nx - lastX, dy = ny - lastY;
                    if (dx == 0 && dy == 0) continue;                               // a still mouse sends nothing
                    lastX = nx; lastY = ny;
                    double v = Math.Sqrt((double)dx * dx + (double)dy * dy) / dtNominal;
                    double g = gain(v);
                    px += g * dx; py += g * dy;
                    cx = (int)Math.Floor(px + 0.5); cy = (int)Math.Floor(py + 0.5);
                    cap.Add(t, cap.Device, 0, dx, dy, cx, cy);
                }
                t += 0.4;                                                            // a pause between sweeps
            }
            return cap;
        }
    }
}
