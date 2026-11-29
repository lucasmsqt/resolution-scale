using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using TelaUtil;

// Integration checks use the current mode unchanged. --driver also creates and
// removes one temporary mode, without switching the active display resolution.
class Tests
{
    static void Assert(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); Console.WriteLine("PASS: " + name); }
    static void WaitUntil(Func<bool> condition, int ms)
    {
        var clock = Stopwatch.StartNew();
        while (!condition()) { if (clock.ElapsedMilliseconds > ms) throw new Exception("Timeout waiting for watchdog"); Thread.Sleep(100); }
    }
    static int Main(string[] args)
    {
        Native.SetProcessDPIAware();
        if (args.Length == 3 && args[0] == "--guard") return ResolutionTrial.RunGuard(int.Parse(args[1]), args[2]);
        try {
            if (args.Length == 1 && args[0] == "--crash-child") {
                var childDisplay = Native.Displays()[0];
                var childTrial = new ResolutionTrial();
                childTrial.Begin(childDisplay, Native.Current(childDisplay.Device));
                Environment.Exit(0); // Deliberately bypass Dispose, as in a crash.
            }
            if (File.Exists(Storage.RecoveryPath)) throw new Exception("Existing recovery state: close the current test before running integration checks.");
            Assert(Marshal.SizeOf(typeof(DevMode)) == 220 && Marshal.SizeOf(typeof(AdapterInfo)) == 1572 && Marshal.SizeOf(typeof(ModeInfo)) == 56, "Native ABI structure sizes");
            Assert(Marshal.SizeOf(typeof(DetailedTimingX2)) == 56 && Marshal.SizeOf(typeof(ModeInfoX2)) == 76 && Marshal.OffsetOf(typeof(DetailedTimingX2), "PixelClock").ToInt32() == 40, "AMD 32-bit timing ABI supports high pixel clocks");
            var display = Native.Displays()[0];
            var before = Native.Current(display.Device);
            Assert(Native.Find(display.Device, (int)before.Width, (int)before.Height, (int)before.Frequency).HasValue, "Current mode enumerated by Windows");
            string roundtrip = Path.Combine(Storage.DirectoryPath, "test-roundtrip.json");
            Storage.Write(roundtrip, new Recovery { Original = before, Device = display.Device, MonitorId = display.MonitorId, NvidiaDisplayId = 1070, NvidiaWidth = 2048, NvidiaHeight = 1440, NvidiaHz = 60 });
            var decoded = Storage.Read<Recovery>(roundtrip);
            Assert(decoded.Original.Width == before.Width && decoded.Original.Height == before.Height && decoded.Original.Frequency == before.Frequency && decoded.MonitorId == display.MonitorId, "Recovery JSON preserves native mode and monitor identity");
            Assert(decoded.NvidiaDisplayId == 1070 && decoded.NvidiaWidth == 2048 && decoded.NvidiaHeight == 1440 && decoded.NvidiaHz == 60, "NVIDIA trial identity and requested mode survive durable recovery serialization");
            File.Delete(roundtrip);
            using (var trial = new ResolutionTrial()) {
                trial.Begin(display, before);
                Assert(File.Exists(Storage.RecoveryPath), "Watchdog handshake and durable recovery before apply");
                trial.Revert();
                Assert(!trial.Pending && !File.Exists(Storage.RecoveryPath), "Explicit revert cleans up transaction");
            }
            using (var trial = new ResolutionTrial()) {
                trial.Begin(display, before);
                var saved = Storage.Read<Recovery>(Storage.RecoveryPath);
                try { trial.Keep(); Assert(!trial.Pending && !File.Exists(Storage.RecoveryPath), "Confirm persists mode and stops watchdog without a rollback race"); }
                finally { ResolutionTrial.Restore(saved); }
            }
            using (var trial = new ResolutionTrial()) {
                trial.Begin(display, before);
                var state = Storage.Read<Recovery>(Storage.RecoveryPath);
                state.DeadlineUtcTicks = DateTime.UtcNow.AddSeconds(-1).Ticks;
                Storage.Write(Storage.RecoveryPath, state);
                WaitUntil(() => !File.Exists(Storage.RecoveryPath), 8000);
                Assert(true, "Watchdog reverts an expired trial independently of UI timer");
                trial.Revert();
            }
            using (var child = Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "--crash-child") { UseShellExecute = false, CreateNoWindow = true })) {
                Assert(child.WaitForExit(10000) && child.ExitCode == 0, "Trial process exited without disposing recovery");
                WaitUntil(() => !File.Exists(Storage.RecoveryPath), 8000);
                Assert(true, "Watchdog restores after parent process dies");
            }
            var after = Native.Current(display.Device);
            Assert(after.Width == before.Width && after.Height == before.Height && after.Frequency == before.Frequency, "Original active resolution preserved");
            if (args.Length == 1 && (args[0] == "--driver" || args[0] == "--driver-high")) using (var amd = new Amd()) {
                var target = amd.Target(display);
                Assert(target.Supported, "AMD custom resolution capability");
                bool high = args[0] == "--driver-high";
                int w = high ? 2160 : 2032, h = 1440, hz = high ? 165 : 60;
                Assert(!Native.Find(display.Device, w, h, hz).HasValue, "Temporary test mode does not already exist");
                bool attempted = false;
                try {
                    var mode = amd.Calculate(target, w, h, hz);
                    Assert(mode.Width == w && mode.Height == h && mode.Timing.HDisplay == w, "Driver-generated CVT-RB timing");
                    if (high) {
                        var extended = amd.CalculateExtended(target, w, h, hz);
                        Assert(extended.Timing.PixelClock > short.MaxValue && extended.Timing.PixelClock > 0 && mode.Timing.PixelClock < 0, "165 Hz regression: extended pixel clock stays positive instead of wrapping to negative");
                    }
                    attempted = true; amd.Register(target, mode);
                    Assert(Native.Find(display.Device, w, h, hz).HasValue, "New custom mode appears in Windows enumeration");
                    Assert(amd.LastRegistrationApi == "ADL2_Display_ModeTimingOverrideX2_Set", "Registration uses the extended AMD timing API");
                    using (var fresh = new Amd()) Assert(fresh.Target(display).Supported && Native.Find(display.Device,w,h,hz).HasValue, "Registration survives a fresh ADL connection");
                } finally { if (attempted) amd.Delete(target, w, h, hz); }
                Assert(!Native.Find(display.Device,w,h,hz).HasValue, "Temporary mode removed from Windows");
                var final = Native.Current(display.Device);
                Assert(final.Width == before.Width && final.Height == before.Height && final.Frequency == before.Frequency, "Driver registration tests preserve the active display mode");
            }
            Console.WriteLine("All checks passed.");
            return 0;
        } catch (Exception ex) { Console.WriteLine(ex); return 1; }
    }
}
