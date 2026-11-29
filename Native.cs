using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace TelaUtil
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public ushort SpecVersion, DriverVersion, Size, DriverExtra;
        public uint Fields;
        public int X, Y;
        public uint Orientation, FixedOutput;
        public short Color, Duplex, YResolution, TTOption, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
        public ushort LogPixels;
        public uint BitsPerPel, Width, Height, DisplayFlags, Frequency;
        public uint ICMMethod, ICMIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
        public static DevMode Empty() { return new DevMode { Size = (ushort)Marshal.SizeOf(typeof(DevMode)) }; }
    }
    public sealed class Display
    {
        public string Device { get; set; }
        public string MonitorId { get; set; }
        public string AdapterName { get; set; }
        public string Vendor { get; set; }
        public bool Primary { get; set; }
        public DevMode Mode;
        public override string ToString() { return (Primary ? "Principal · " : "Monitor · ") + Mode.Width + " × " + Mode.Height + " · " + Device.Replace("\\\\.\\", ""); }
    }
    public static class Native
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DisplayDevice
        {
            public int Size;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string device, uint number, ref DisplayDevice info, uint flags);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct MonitorInfo
        {
            public int Size;
            public int Left, Top, Right, Bottom, WorkLeft, WorkTop, WorkRight, WorkBottom;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
        }
        delegate bool MonitorEnum(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorEnum callback, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool EnumDisplaySettingsEx(string device, int number, ref DevMode mode, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int ChangeDisplaySettingsEx(string device, ref DevMode mode, IntPtr hwnd, uint flags, IntPtr param);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
        public static List<Display> Displays()
        {
            var list = new List<Display>();
            MonitorEnum callback = delegate(IntPtr h, IntPtr dc, IntPtr r, IntPtr data) {
                var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
                if (GetMonitorInfo(h, ref info)) {
                    var dd = new DisplayDevice { Size = Marshal.SizeOf(typeof(DisplayDevice)) };
                    EnumDisplayDevices(info.Device, 0, ref dd, 1);
                    var screen = new Display { Device = info.Device, MonitorId = dd.Id, Primary = (info.Flags & 1) != 0, Mode = Current(info.Device) };
                    ReadAdapter(screen);
                    list.Add(screen);
                }
                return true;
            };
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
            list.Sort((a,b) => b.Primary.CompareTo(a.Primary));
            return list;
        }
        internal static string VendorFromId(string id)
        {
            if (string.IsNullOrEmpty(id)) return "Outro";
            if (id.IndexOf("VEN_10DE", StringComparison.OrdinalIgnoreCase) >= 0) return "NVIDIA";
            if (id.IndexOf("VEN_1002", StringComparison.OrdinalIgnoreCase) >= 0) return "AMD";
            if (id.IndexOf("VEN_8086", StringComparison.OrdinalIgnoreCase) >= 0) return "Intel";
            return "Outro";
        }
        static void ReadAdapter(Display screen)
        {
            screen.Vendor = "Outro";
            for (uint i = 0; i < 128; i++) {
                var dd = new DisplayDevice { Size = Marshal.SizeOf(typeof(DisplayDevice)) };
                if (!EnumDisplayDevices(null, i, ref dd, 0)) break;
                if (!string.Equals(dd.Name, screen.Device, StringComparison.OrdinalIgnoreCase)) continue;
                screen.AdapterName = dd.Description; screen.Vendor = VendorFromId(dd.Id); return;
            }
        }
        public static DevMode Current(string device)
        {
            var mode = DevMode.Empty();
            if (!EnumDisplaySettingsEx(device, -1, ref mode, 0)) throw new InvalidOperationException("Não foi possível ler a resolução de " + device);
            return mode;
        }
        public static List<DevMode> Modes(string device)
        {
            var list = new List<DevMode>();
            for (int i = 0; i < 10000; i++) {
                var m = DevMode.Empty();
                if (!EnumDisplaySettingsEx(device, i, ref m, 0)) break;
                list.Add(m);
            }
            return list;
        }
        public static DevMode? Find(string device, int width, int height, int hz)
        {
            foreach (var m in Modes(device)) if (m.Width == width && m.Height == height && m.Frequency == hz && m.BitsPerPel == 32 && (m.DisplayFlags & 2) == 0) return m;
            return null;
        }
        public static void Apply(string device, DevMode m, bool persist)
        {
            // Only pass driver-enumerated modes. Test first; never enable unsafe modes.
            m.Fields = 0x40000 | 0x80000 | 0x100000 | 0x400000;
            int test = ChangeDisplaySettingsEx(device, ref m, IntPtr.Zero, 2, IntPtr.Zero);
            if (test != 0) throw new InvalidOperationException("O Windows recusou o teste da resolução (código " + test + ").");
            int result = ChangeDisplaySettingsEx(device, ref m, IntPtr.Zero, persist ? 1u : 0u, IntPtr.Zero);
            if (result != 0) throw new InvalidOperationException("Não foi possível aplicar a resolução (código " + result + ").");
        }
    }
}
