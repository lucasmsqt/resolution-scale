using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace TelaUtil
{
    public sealed class ResolutionTrial : IDisposable
    {
        Recovery recovery;
        EventWaitHandle stop;
        Mutex gate;
        Process guard;
        Action verifyLayout;
        public bool Pending { get { return recovery != null; } }
        public bool NvidiaRegistration { get { return recovery != null && recovery.NvidiaDisplayId.HasValue; } }
        public void Begin(Display display, DevMode mode, LayoutSnapshot aligned = null, uint? nvidiaDisplayId = null, NvCustomDisplay? custom = null)
        {
            BeginCore(display, mode, aligned, nvidiaDisplayId, custom, null);
        }
        public void BeginLeft(Display display, int width, int height)
        {
            var panel = DisplayLayout.ReferenceSize(display);
            if (width < 640 || height < 480 || width > panel[0] || height > panel[1] || display.Mode.Orientation != 0)
                throw new InvalidOperationException("Escolha um tamanho que caiba no monitor em orientação Paisagem.");
            BeginCore(display, display.Mode, null, null, null, delegate {
                bool nvidia = display.Vendor == "NVIDIA";
                double signalHz = DisplayLayout.SignalHz(recovery.Layout, display);
                if (nvidia) DisplayLayout.UseFullDesktop(display, panel);
                bool forceModeSet = nvidia && recovery.Layout.PathCount == 1;
                try { DisplayLayout.Apply(DisplayLayout.Left(display, width, height), false, forceModeSet: forceModeSet); }
                catch (LayoutRejectedException) {
                    // Let Windows negotiate timings only for a single output. Check the actual result below.
                    if (!nvidia || recovery.Layout.PathCount != 1) throw;
                    var negotiated = DisplayLayout.Left(display, width, height, true);
                    DisplayLayout.Apply(negotiated, false, false, true, forceModeSet);
                }
                verifyLayout = delegate {
                    DisplayLayout.VerifyLeft(display, width, height, panel, signalHz);
                };
                verifyLayout();
            });
        }
        internal void BeginRefresh(Display display, int hz, LayoutSnapshot layout)
        {
            DisplayLayout.Apply(layout, false, true);
            BeginCore(display, display.Mode, null, null, null, delegate {
                DisplayLayout.Apply(layout, false, forceModeSet: true);
                verifyLayout = () => DisplayLayout.VerifyRefresh(display, (int)display.Mode.Width, (int)display.Mode.Height, hz);
                verifyLayout();
            });
        }
        void BeginCore(Display display, DevMode mode, LayoutSnapshot aligned, uint? nvidiaDisplayId, NvCustomDisplay? custom, Action applyLeft)
        {
            if (Pending) throw new InvalidOperationException("Confirme ou reverta o teste atual primeiro.");
            if (File.Exists(Storage.RecoveryPath)) throw new InvalidOperationException("Existe uma restauração pendente. Restaure a resolução antes de testar outra.");
            var reg = DevMode.Empty();
            if (!Native.EnumDisplaySettingsEx(display.Device, -2, ref reg, 0)) reg = Native.Current(display.Device);
            recovery = new Recovery { Token = Guid.NewGuid().ToString("N"), Device = display.Device, MonitorId = display.MonitorId, Original = Native.Current(display.Device), Registry = reg, DeadlineUtcTicks = DateTime.UtcNow.AddSeconds(20).Ticks };
            if (nvidiaDisplayId.HasValue && !custom.HasValue) { recovery = null; throw new ArgumentException("A resolução de teste não foi informada."); }
            recovery.Layout = DisplayLayout.Capture();
            recovery.LayoutTrial = aligned != null || applyLeft != null;
            if (nvidiaDisplayId.HasValue) {
                recovery.NvidiaDisplayId = nvidiaDisplayId;
                recovery.NvidiaWidth = (int)custom.Value.Width; recovery.NvidiaHeight = (int)custom.Value.Height;
                recovery.NvidiaHz = custom.Value.Timing.Extra.LogicalHz != 0 ? custom.Value.Timing.Extra.LogicalHz : (int)Math.Round(custom.Value.Timing.Extra.HzTimes1000 / 1000.0);
            }
            Storage.Write(Storage.RecoveryPath, recovery);
            stop = new EventWaitHandle(false, EventResetMode.ManualReset, "Local\\TelaUtil.Stop." + recovery.Token);
            gate = new Mutex(false, "Local\\TelaUtil.Gate." + recovery.Token);
            try {
                using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset, "Local\\TelaUtil.Ready." + recovery.Token)) {
                    guard = Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "--guard " + Process.GetCurrentProcess().Id + " " + recovery.Token) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden });
                    if (!ready.WaitOne(5000)) throw new InvalidOperationException("O processo de restauração automática não iniciou. A resolução não foi alterada.");
                }
            } catch { Abort(); throw; }
            try {
                if (nvidiaDisplayId.HasValue) {
                    using (var nv = new Nvidia()) nv.Try(nvidiaDisplayId.Value, custom.Value);
                    for (int attempt = 0; ; attempt++) {
                        var current = Native.Current(display.Device);
                        if (current.Width == recovery.NvidiaWidth && current.Height == recovery.NvidiaHeight && Math.Abs((int)current.Frequency - recovery.NvidiaHz) <= 1) break;
                        if (attempt == 15) throw new InvalidOperationException("O driver manteve " + current.Width + " × " + current.Height + " a " + current.Frequency + " Hz. O teste será revertido.");
                        Thread.Sleep(100);
                    }
                }
                else if (applyLeft != null) applyLeft();
                else if (aligned == null) Native.Apply(display.Device, mode, false);
                else DisplayLayout.Apply(aligned, false);
            }
            catch (Exception ex) { Storage.Log("Falha ao aplicar o teste: " + ex.Message); Revert(); throw; }
        }
        public void Keep()
        {
            if (!Pending) throw new InvalidOperationException("Não há um teste em andamento.");
            EnterGate(gate);
            try {
                if (!File.Exists(Storage.RecoveryPath) || DateTime.UtcNow.Ticks >= recovery.DeadlineUtcTicks || guard == null || guard.HasExited)
                    throw new InvalidOperationException("O teste expirou. A resolução anterior será restaurada.");
                if (recovery.NvidiaDisplayId.HasValue) {
                    var current = Native.Current(recovery.Device);
                    if (current.Width != recovery.NvidiaWidth || current.Height != recovery.NvidiaHeight || Math.Abs((int)current.Frequency - recovery.NvidiaHz) > 1)
                        throw new InvalidOperationException("A resolução mudou durante o teste e não será salva.");
                    using (var nv = new Nvidia()) {
                        uint id = nv.DisplayId(recovery.Device);
                        nv.Save(id);
                        nv.Revert(id);
                    }
                    var saved = Native.Find(recovery.Device, recovery.NvidiaWidth, recovery.NvidiaHeight, recovery.NvidiaHz);
                    if (!saved.HasValue) saved = Native.Find(recovery.Device, recovery.NvidiaWidth, recovery.NvidiaHeight, (int)current.Frequency);
                    if (!saved.HasValue) throw new InvalidOperationException("O driver aceitou salvar, mas o Windows ainda não lista a resolução. A configuração anterior será restaurada; o perfil foi preservado.");
                    Native.Apply(recovery.Device, saved.Value, true);
                }
                else if (recovery.LayoutTrial) {
                    if (verifyLayout != null) verifyLayout();
                    DisplayLayout.Apply(DisplayLayout.Capture(), true);
                    if (verifyLayout != null) verifyLayout();
                }
                else Native.Apply(recovery.Device, Native.Current(recovery.Device), true);
                if (stop != null) stop.Set();
                if (File.Exists(Storage.RecoveryPath)) File.Delete(Storage.RecoveryPath);
            } finally { gate.ReleaseMutex(); }
            Abort();
        }
        void Abort()
        {
            if (stop != null) stop.Set();
            if (guard != null && !guard.HasExited && !guard.WaitForExit(3000)) throw new InvalidOperationException("Aguarde o processo de restauração encerrar.");
            if (File.Exists(Storage.RecoveryPath)) File.Delete(Storage.RecoveryPath);
            if (stop != null) stop.Dispose();
            if (guard != null) guard.Dispose();
            if (gate != null) gate.Dispose();
            gate = null;
            stop = null; guard = null; recovery = null; verifyLayout = null;
        }
        public bool Revert(Func<DevMode, bool> confirmCurrent = null)
        {
            if (!Pending) return true;
            bool restored = true;
            EnterGate(gate);
            try {
                if (File.Exists(Storage.RecoveryPath)) restored = RestoreOrKeepCurrent(recovery, confirmCurrent);
                if (stop != null) stop.Set();
            } finally { gate.ReleaseMutex(); }
            Abort();
            return restored;
        }
        static void EnterGate(Mutex mutex) { try { mutex.WaitOne(); } catch (AbandonedMutexException) { } }
        static Display RecoveryDisplay(Recovery r)
        {
            foreach (var display in Native.Displays())
                if (display.Device == r.Device && display.MonitorId == r.MonitorId && !string.IsNullOrEmpty(r.MonitorId)) return display;
            throw new InvalidOperationException("O monitor do teste foi desconectado. Reconecte-o para restaurar.");
        }
        internal static bool CanKeepPersistedMode(Recovery r)
        {
            if (!r.NvidiaDisplayId.HasValue || r.Layout == null || DateTime.UtcNow.Ticks < r.DeadlineUtcTicks) return false;
            var display = RecoveryDisplay(r);
            if (ReferenceEquals(r.Layout, DisplayLayout.RebindAdapter(r.Layout, DisplayLayout.Capture()))) return false;
            var reg = DevMode.Empty();
            return Native.EnumDisplaySettingsEx(r.Device, -2, ref reg, 0)
                && display.Mode.Width == r.NvidiaWidth && display.Mode.Height == r.NvidiaHeight && display.Mode.Frequency == r.NvidiaHz
                && reg.Width == display.Mode.Width && reg.Height == display.Mode.Height && reg.Frequency == display.Mode.Frequency;
        }
        internal static bool RestoreOrKeepCurrent(Recovery r, Func<DevMode, bool> confirmCurrent)
        {
            try { Restore(r); return true; }
            catch (LayoutRejectedException) {
                if (confirmCurrent == null || !TryKeepCurrent(r, confirmCurrent, Storage.RecoveryPath)) throw;
                return false;
            }
        }
        internal static bool TryKeepCurrent(Recovery r, Func<DevMode, bool> confirmCurrent, string recoveryPath)
        {
            var current = RecoveryDisplay(r).Mode;
            if (!RegistryMatches(r.Device, current) || !confirmCurrent(current)) return false;
            if (!SameMode(RecoveryDisplay(r).Mode, current) || !RegistryMatches(r.Device, current)
                || Storage.Read<Recovery>(recoveryPath).Token != r.Token) return false;
            File.Move(recoveryPath, recoveryPath + "." + Guid.NewGuid().ToString("N") + ".bak");
            return true;
        }
        public static void Restore(Recovery r)
        {
            RecoveryDisplay(r);
            var layout = r.Layout == null ? null : DisplayLayout.RebindAdapter(r.Layout, DisplayLayout.Capture());
            // A trial on a previous adapter instance cannot be reverted on the new one.
            if (r.NvidiaDisplayId.HasValue && ReferenceEquals(layout, r.Layout)) {
                try { using (var nv = new Nvidia()) nv.Revert(nv.DisplayId(r.Device)); }
                catch (Exception ex) { Storage.Log("Reversão NVAPI indisponível; restaurando pelo Windows: " + ex.Message); }
            }
            if (layout != null) DisplayLayout.Apply(layout, true);
            // Restore the saved registry mode independently of the live mode.
            var registry = r.Registry;
            // CCD can already have persisted a custom refresh rate that GDI cannot set.
            int result = RegistryMatches(r.Device, registry) ? 0 : SaveRegistryMode(r.Device, registry);
            if (result == -2 && (registry.Frequency == 59 || registry.Frequency == 60)) {
                // ENUM_REGISTRY_SETTINGS can report 59 for a nominal 60 Hz mode.
                var equivalent = Native.Find(r.Device, (int)registry.Width, (int)registry.Height, registry.Frequency == 59 ? 60 : 59);
                if (equivalent.HasValue && equivalent.Value.BitsPerPel == registry.BitsPerPel && equivalent.Value.Orientation == registry.Orientation)
                    result = SaveRegistryMode(r.Device, equivalent.Value);
            }
            if (result != 0) throw new InvalidOperationException("Falha ao restaurar a configuração salva: " + result);
            // A second legacy modeset after restoring CCD can re-center a desktop
            // that was already aligned before the trial. The full snapshot wins.
            if (r.Layout == null) Native.Apply(r.Device, r.Original, false);
        }
        internal static bool RegistryMatches(string device, DevMode expected)
        {
            var saved = DevMode.Empty();
            return Native.EnumDisplaySettingsEx(device, -2, ref saved, 0) && SameMode(saved, expected);
        }
        static bool SameMode(DevMode saved, DevMode expected)
        {
            return saved.Width == expected.Width && saved.Height == expected.Height
                && saved.Frequency == expected.Frequency && saved.BitsPerPel == expected.BitsPerPel
                && saved.X == expected.X && saved.Y == expected.Y
                && saved.Orientation == expected.Orientation && saved.DisplayFlags == expected.DisplayFlags
                && saved.FixedOutput == expected.FixedOutput;
        }
        static int SaveRegistryMode(string device, DevMode mode)
        {
            mode.Fields = 0x40000 | 0x80000 | 0x100000 | 0x400000;
            return Native.ChangeDisplaySettingsEx(device, ref mode, IntPtr.Zero, 1 | 0x10000000, IntPtr.Zero);
        }
        public static int RunGuard(int parentId, string token)
        {
            try {
                using (var stop = EventWaitHandle.OpenExisting("Local\\TelaUtil.Stop." + token))
                using (var ready = EventWaitHandle.OpenExisting("Local\\TelaUtil.Ready." + token))
                using (var gate = Mutex.OpenExisting("Local\\TelaUtil.Gate." + token))
                using (var parent = Process.GetProcessById(parentId)) {
                    ready.Set();
                    while (!stop.WaitOne(150)) {
                        if (!File.Exists(Storage.RecoveryPath)) return 0;
                        var r = Storage.Read<Recovery>(Storage.RecoveryPath);
                        if (r.Token != token) return 0;
                        if (parent.HasExited || DateTime.UtcNow.Ticks >= r.DeadlineUtcTicks) {
                            int acquired;
                            try { acquired = WaitHandle.WaitAny(new WaitHandle[] { stop, gate }); }
                            catch (AbandonedMutexException) { acquired = 1; }
                            if (acquired == 0) return 0;
                            try {
                                if (stop.WaitOne(0) || !File.Exists(Storage.RecoveryPath)) return 0;
                                Restore(r);
                                File.Delete(Storage.RecoveryPath);
                                Storage.Log("Restauração automática concluída.");
                                return 0;
                            } finally { gate.ReleaseMutex(); }
                        }
                    }
                }
                return 0;
            } catch (Exception ex) { Storage.Log("Watchdog: " + ex); return 1; }
        }
        public void Dispose() { if (Pending) Revert(); }
    }
}
