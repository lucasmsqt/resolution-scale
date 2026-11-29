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
        public bool Pending { get { return recovery != null; } }
        public bool NvidiaRegistration { get { return recovery != null && recovery.NvidiaDisplayId.HasValue; } }
        public void Begin(Display display, DevMode mode, LayoutSnapshot aligned = null, uint? nvidiaDisplayId = null, NvCustomDisplay? custom = null)
        {
            if (Pending) throw new InvalidOperationException("Confirme ou reverta o teste atual primeiro.");
            if (File.Exists(Storage.RecoveryPath)) throw new InvalidOperationException("Existe uma restauração pendente. Restaure a resolução antes de testar outra.");
            var reg = DevMode.Empty();
            if (!Native.EnumDisplaySettingsEx(display.Device, -2, ref reg, 0)) reg = Native.Current(display.Device);
            recovery = new Recovery { Token = Guid.NewGuid().ToString("N"), Device = display.Device, MonitorId = display.MonitorId, Original = Native.Current(display.Device), Registry = reg, DeadlineUtcTicks = DateTime.UtcNow.AddSeconds(20).Ticks };
            if (nvidiaDisplayId.HasValue && !custom.HasValue) { recovery = null; throw new ArgumentException("A resolução de teste não foi informada."); }
            recovery.Layout = DisplayLayout.Capture();
            recovery.LayoutTrial = aligned != null;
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
                    var current = Native.Current(display.Device);
                    if (current.Width != recovery.NvidiaWidth || current.Height != recovery.NvidiaHeight || Math.Abs((int)current.Frequency - recovery.NvidiaHz) > 1)
                        throw new InvalidOperationException("O driver não aplicou o tamanho/frequência solicitado. O teste será revertido.");
                }
                else if (aligned == null) Native.Apply(display.Device, mode, false);
                else DisplayLayout.Apply(aligned, false);
            }
            catch { Revert(); throw; }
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
                else if (recovery.LayoutTrial) DisplayLayout.Apply(DisplayLayout.Capture(), true);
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
            stop = null; guard = null; recovery = null;
        }
        public void Revert()
        {
            if (!Pending) return;
            EnterGate(gate);
            try {
                if (File.Exists(Storage.RecoveryPath)) Restore(recovery);
                if (stop != null) stop.Set();
            } finally { gate.ReleaseMutex(); }
            Abort();
        }
        static void EnterGate(Mutex mutex) { try { mutex.WaitOne(); } catch (AbandonedMutexException) { } }
        public static void Restore(Recovery r)
        {
            bool match = false;
            foreach (var display in Native.Displays()) if (display.Device == r.Device && display.MonitorId == r.MonitorId) match = true;
            if (!match) throw new InvalidOperationException("O monitor do teste foi desconectado. Reconecte-o para restaurar.");
            if (r.NvidiaDisplayId.HasValue) {
                try { using (var nv = new Nvidia()) nv.Revert(nv.DisplayId(r.Device)); }
                catch (Exception ex) { Storage.Log("Reversão NVAPI indisponível; restaurando pelo Windows: " + ex.Message); }
            }
            if (r.Layout != null) DisplayLayout.Apply(r.Layout, true);
            // Restore the saved registry mode independently of the live mode.
            var registry = r.Registry;
            registry.Fields = 0x40000 | 0x80000 | 0x100000 | 0x400000;
            int result = Native.ChangeDisplaySettingsEx(r.Device, ref registry, IntPtr.Zero, 1 | 0x10000000, IntPtr.Zero);
            if (result != 0) throw new InvalidOperationException("Falha ao restaurar a configuração salva: " + result);
            // A second legacy modeset after restoring CCD can re-center a desktop
            // that was already aligned before the trial. The full snapshot wins.
            if (r.Layout == null) Native.Apply(r.Device, r.Original, false);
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
