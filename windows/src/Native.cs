// Windows calls the recorder uses. Reading only: Raw Input for mouse movement, the cursor position, the monitor
// under the cursor and its scaling. No hooks, no SendInput, nothing is written to any other program.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace WinFeelRecorder
{
    static class Native
    {
        public const int WM_INPUT = 0x00FF, RIM_TYPEMOUSE = 0, RID_INPUT = 0x10000003, RIDI_DEVICENAME = 0x20000007;
        public const uint RIDEV_INPUTSINK = 0x00000100;

        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] public struct MONITORINFO { public int Size; public RECT Monitor, Work; public uint Flags; }
        [StructLayout(LayoutKind.Sequential)] public struct RAWINPUTDEVICE { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }
        [StructLayout(LayoutKind.Sequential)] public struct RAWINPUTDEVICELIST { public IntPtr Device; public uint Type; }

        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(POINT p, uint flags);
        [DllImport("user32.dll")] public static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
        [DllImport("user32.dll")] public static extern bool RegisterRawInputDevices([In] RAWINPUTDEVICE[] devices, uint count, uint size);
        [DllImport("user32.dll")] public static extern uint GetRawInputData(IntPtr raw, uint command, IntPtr data, ref uint size, uint headerSize);
        [DllImport("user32.dll")] public static extern uint GetRawInputDeviceList([Out] RAWINPUTDEVICELIST[] list, ref uint count, uint size);
        [DllImport("user32.dll")] public static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, IntPtr data, ref uint size);
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
        [DllImport("kernel32.dll")] public static extern bool AttachConsole(int pid);

        /// Pixels must be real pixels: without this Windows hands a scaled-down cursor position to a program that
        /// has not said it understands the scaling.
        public static void DpiAware()
        {
            try { if (!SetProcessDpiAwarenessContext(new IntPtr(-4))) SetProcessDPIAware(); }     // per-monitor v2
            catch (EntryPointNotFoundException) { SetProcessDPIAware(); }
        }

        /// The names (device paths) of the mice Raw Input knows, with their handles.
        public static List<KeyValuePair<IntPtr, string>> Mice()
        {
            uint count = 0, sz = (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICELIST));
            GetRawInputDeviceList(null, ref count, sz);
            var list = new RAWINPUTDEVICELIST[count];
            var mice = new List<KeyValuePair<IntPtr, string>>();
            if (count == 0 || GetRawInputDeviceList(list, ref count, sz) == uint.MaxValue) return mice;
            foreach (var d in list.Where(d => d.Type == RIM_TYPEMOUSE))
            {
                uint size = 0; string name = "";
                GetRawInputDeviceInfo(d.Device, RIDI_DEVICENAME, IntPtr.Zero, ref size);
                if (size > 0)
                {
                    IntPtr buf = Marshal.AllocHGlobal((int)size * 2);
                    try { if (GetRawInputDeviceInfo(d.Device, RIDI_DEVICENAME, buf, ref size) != uint.MaxValue) name = Marshal.PtrToStringUni(buf); }
                    finally { Marshal.FreeHGlobal(buf); }
                }
                mice.Add(new KeyValuePair<IntPtr, string>(d.Device, name));
            }
            return mice;
        }

        /// The screen the cursor is on now, in real pixels, and its scaling.
        public static bool CursorScreen(out Rect rect, out string scale)
        {
            rect = new Rect(); scale = "unknown";
            POINT p; if (!GetCursorPos(out p)) return false;
            IntPtr mon = MonitorFromPoint(p, 2);                       // nearest
            var mi = new MONITORINFO { Size = Marshal.SizeOf(typeof(MONITORINFO)) };
            if (!GetMonitorInfo(mon, ref mi)) return false;
            rect = new Rect(mi.Monitor.Left, mi.Monitor.Top, mi.Monitor.Right - mi.Monitor.Left, mi.Monitor.Bottom - mi.Monitor.Top);
            uint dx, dy;
            try { if (GetDpiForMonitor(mon, 0, out dx, out dy) == 0) scale = (dx * 100 / 96).ToString(CultureInfo.InvariantCulture) + "%"; }
            catch (Exception) { }
            return rect.W > 0 && rect.H > 0;
        }

        static string Reg(RegistryKey k, string name)
        {
            return k == null ? "unknown" : Convert.ToString(k.GetValue(name, "unknown"), CultureInfo.InvariantCulture);
        }

        /// The Windows pointer settings (speed slider, "Enhance pointer precision", its curve): mouse settings only.
        public static void PointerSettings(RecordingInfo info)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Mouse"))
                {
                    string speed = Reg(k, "MouseSpeed");
                    info.Setting = "mouse_sensitivity:" + Reg(k, "MouseSensitivity")
                        + ",enhance_pointer_precision:" + (speed == "0" ? "off" : speed == "unknown" ? "unknown" : "on");
                    info.MouseSpeed = speed + " thresholds " + Reg(k, "MouseThreshold1") + "/" + Reg(k, "MouseThreshold2");
                    info.SmoothX = RecordingFile.SmoothCurve(k == null ? null : k.GetValue("SmoothMouseXCurve") as byte[]);
                    info.SmoothY = RecordingFile.SmoothCurve(k == null ? null : k.GetValue("SmoothMouseYCurve") as byte[]);
                }
            }
            catch (Exception) { }
        }
    }
}
