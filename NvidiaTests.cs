using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using TelaUtil;

// NVAPI protocol simulation. No NVIDIA hardware is accessed or required.
class NvidiaTests
{
    static void Assert(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); Console.WriteLine("PASS: " + name); }
    sealed class Driver
    {
        readonly Dictionary<uint, Delegate> functions = new Dictionary<uint, Delegate>();
        public bool Trial, Saved;
        public int Unloads, TryError;
        public NvCustomDisplay Last;
        public uint Missing;
        public Driver()
        {
            functions[0x0150e828] = new Nvidia.Simple(() => 0);
            functions[0xd22bdd7e] = new Nvidia.Simple(() => { Unloads++; return 0; });
            functions[0xae457190] = new Nvidia.DisplayIdByName(delegate(string name, out uint id) { id = 1070; return name == "\\\\.\\DISPLAY1" ? 0 : -5; });
            functions[0x9ea74659] = new Nvidia.PhysicalGpu(delegate(uint id, out IntPtr gpu) { gpu = new IntPtr(7); return id == 1070 ? 0 : -5; });
            functions[0xceee8e9f] = new Nvidia.GpuName(delegate(IntPtr gpu, StringBuilder name) { name.Append("NVIDIA GeForce GTX 1070"); return 0; });
            functions[0x175167e9] = new Nvidia.GetTiming(delegate(uint id, ref NvTimingInput input, out NvTiming timing) {
                if (id != 1070 || input.Type != 6 || input.Flags.InterlaceAndReserved != 0 || input.Flags.TvFormatOrTimingId != 0 || input.Flags.Scaling != 0 || input.Version != 0x10020 || input.Hz != 60) throw new Exception("Bad CVT-RB input ABI");
                timing = new NvTiming { HVisible = (ushort)input.Width, VVisible = (ushort)input.Height, HTotal = (ushort)(input.Width + 160), VTotal = (ushort)(input.Height + 41), PixelClock = 19600,
                    Extra = new NvTimingExtra { LogicalHz = 60, HzTimes1000 = 60000, Name = new byte[40] } };
                return 0;
            });
            functions[0xa2072d59] = new Nvidia.EnumCustom(delegate(uint id, uint index, ref NvCustomDisplay mode) {
                if (mode.Version != 0x10090 || mode.Timing.Extra.Name.Length != 40) throw new Exception("Bad custom mode enumeration ABI");
                if (!Saved || index != 0) return -7;
                mode = Last; return 0;
            });
            functions[0x1f7db630] = new Nvidia.Custom(delegate(uint[] ids, uint count, ref NvCustomDisplay mode) {
                if (count != 1 || ids[0] != 1070 || mode.Partition.Left != 0 || mode.Partition.Top != 0 || mode.Partition.Right != 1 || mode.Partition.Bottom != 1 || mode.XRatio != 1 || mode.YRatio != 1 || mode.Depth != 32 || mode.ColorFormat != 21 || mode.Flags != 0)
                    throw new Exception("Invalid custom trial flags or source partition");
                if (TryError != 0) return TryError;
                Last = mode; Trial = true; return 0;
            });
            functions[0x49882876] = new Nvidia.SaveCustom(delegate(uint[] ids, uint count, uint outputOnly, uint monitorOnly) {
                if (!Trial || count != 1 || ids[0] != 1070 || outputOnly != 1 || monitorOnly != 1) return -5;
                Saved = true; return 0;
            });
            functions[0xcbbd40f0] = new Nvidia.RevertCustom(delegate(uint[] ids, uint count) { if (count != 1 || ids[0] != 1070) return -5; Trial = false; return 0; });
            functions[0x552e5b9b] = new Nvidia.Custom(delegate(uint[] ids, uint count, ref NvCustomDisplay mode) {
                if (count != 1 || ids[0] != 1070 || mode.Width != Last.Width || mode.Timing.PixelClock != Last.Timing.PixelClock) return -5;
                Saved = false; return 0;
            });
        }
        public IntPtr Query(uint id) { Delegate fn; return id != Missing && functions.TryGetValue(id, out fn) ? Marshal.GetFunctionPointerForDelegate(fn) : IntPtr.Zero; }
    }
    static int Main()
    {
        try {
            Assert(Marshal.SizeOf(typeof(NvTimingExtra)) == 64 && Marshal.SizeOf(typeof(NvTiming)) == 96 && Marshal.SizeOf(typeof(NvTimingFlags)) == 12 && Marshal.SizeOf(typeof(NvTimingInput)) == 32 && Marshal.SizeOf(typeof(NvCustomDisplay)) == 144, "NVAPI revision-1 ABI sizes");
            Assert(Marshal.OffsetOf(typeof(NvTimingInput), "Flags").ToInt32() == 16 && Marshal.OffsetOf(typeof(NvTimingInput), "Type").ToInt32() == 28, "GetTiming input matches native flag and override offsets");
            Assert(Marshal.OffsetOf(typeof(NvTiming), "PixelClock").ToInt32() == 28 && Marshal.OffsetOf(typeof(NvCustomDisplay), "Timing").ToInt32() == 44 && Marshal.OffsetOf(typeof(NvCustomDisplay), "Flags").ToInt32() == 140, "NVAPI field alignment matches official headers");
            Assert(Native.VendorFromId("PCI\\VEN_10DE&DEV_1B81") == "NVIDIA" && Native.VendorFromId("PCI\\VEN_1002&DEV_73DF") == "AMD" && Native.VendorFromId("PCI\\VEN_8086") == "Intel" && Native.VendorFromId(null) == "Outro", "Per-monitor vendor routing including GTX 1070 PCI vendor");
            var driver = new Driver();
            using (var api = new Nvidia(driver.Query)) {
                var target = api.Target(new Display { Device = "\\\\.\\DISPLAY1" });
                Assert(target.GPU.Contains("GTX 1070") && target.DisplayId == 1070 && target.Supported, "NVIDIA display mapping and capability discovery (simulated GTX 1070)");
                var mode = api.Calculate(target.DisplayId, 2048, 1440, 60);
                IntPtr buffer = Marshal.AllocHGlobal(144);
                try {
                    Marshal.StructureToPtr(mode, buffer, false);
                    var decoded = (NvCustomDisplay)Marshal.PtrToStructure(buffer, typeof(NvCustomDisplay));
                    Assert(decoded.Width == 2048 && decoded.Timing.HVisible == 2048 && decoded.Timing.Extra.HzTimes1000 == 60000 && decoded.Version == 0x10090, "Nested custom mode survives native marshaling");
                } finally { Marshal.FreeHGlobal(buffer); }
                api.Try(target.DisplayId, mode); api.Revert(target.DisplayId);
                Assert(!driver.Trial && !api.FindCustom(target.DisplayId, 2048, 1440, 60).HasValue, "Canceling NVIDIA trial does not save a custom mode");
                api.Try(target.DisplayId, mode); api.Save(target.DisplayId); api.Revert(target.DisplayId);
                Assert(!driver.Trial && api.FindCustom(target.DisplayId, 2048, 1440, 60).HasValue, "Try, confirm, save and revert preserves saved mode");
                Assert(!api.FindCustom(target.DisplayId, 2048, 1440, 75).HasValue && !api.FindCustom(target.DisplayId, 1920, 1440, 60).HasValue, "Deletion lookup matches size and refresh instead of choosing another mode");
                api.Delete(target.DisplayId, api.FindCustom(target.DisplayId, 2048, 1440, 60).Value);
                Assert(!driver.Saved, "Exact enumerated custom timing deleted");
                driver.TryError = -104; bool unsupported = false;
                try { api.Try(target.DisplayId, mode); } catch (InvalidOperationException ex) { unsupported = ex.Message.Contains("-104") && ex.Message.Contains("recurso"); }
                Assert(unsupported && !driver.Trial, "Unsupported NVIDIA connection returns actionable error");
                bool rejected = false;
                try { var bad = mode.Timing; bad.HVisible = 0; Nvidia.BuildMode(2048, 1440, bad); } catch (InvalidOperationException) { rejected = true; }
                Assert(rejected, "Invalid driver timing rejected before a display change");
            }
            Assert(driver.Unloads == 1, "NVAPI reference released once");
            var missing = new Driver { Missing = 0x1f7db630 }; bool unavailable = false;
            try { using (var api = new Nvidia(missing.Query)) { } } catch (InvalidOperationException ex) { unavailable = ex.Message.Contains("função necessária"); }
            Assert(unavailable && missing.Unloads == 1, "Missing driver entry point handled and initialization cleaned up");
            if (!FileExistsNvapi()) {
                bool noDriver = false;
                try { using (var api = new Nvidia()) { } } catch (InvalidOperationException ex) { noDriver = ex.Message.Contains("Driver de vídeo compatível não encontrado"); }
                Assert(noDriver, "Absent NVIDIA driver handled without loading AMD or crashing");
            }
            Console.WriteLine("All NVIDIA protocol checks passed. Physical GTX 1070 validation remains required."); return 0;
        } catch (Exception ex) { Console.WriteLine(ex); return 1; }
    }
    static bool FileExistsNvapi() { return System.IO.File.Exists(System.IO.Path.Combine(Environment.SystemDirectory, "nvapi64.dll")); }
}
