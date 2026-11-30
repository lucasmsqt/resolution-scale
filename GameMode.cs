using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace TelaUtil
{
    public sealed class GameRecovery
    {
        public string Token { get; set; }
        public string Device { get; set; }
        public string MonitorId { get; set; }
        public LayoutSnapshot Layout { get; set; }
        public WindowRect WorkArea { get; set; }
        public WindowRect Target { get; set; }
        public WindowRect WorkingTarget { get; set; }
        public GameWindowSnapshot Window { get; set; }
        public long DeadlineUtcTicks { get; set; }
    }
    public sealed class GameMode : IDisposable
    {
        public static string RecoveryPath { get { return Path.Combine(Storage.DirectoryPath, "game-recovery.json"); } }
        GameRecovery state;
        EventWaitHandle stop;
        Mutex gate;
        Process guard;
        int unsuccessfulFits;
        public bool Active { get { return state != null; } }
        public bool WorkAreaOnly { get { return Active && state.Window == null; } }
        public bool Pending { get { return Active && state.DeadlineUtcTicks != 0; } }
        public void Begin(Display display, int width, int height, GameCandidate game)
        {
            if (game == null) throw new ArgumentNullException("game");
            BeginSession(display, width, height, game);
        }
        public void BeginWorkArea(Display display, int width, int height)
        {
            BeginSession(display, width, height, null);
        }
        void BeginSession(Display display, int width, int height, GameCandidate game)
        {
            if (Active || File.Exists(RecoveryPath) || File.Exists(Storage.RecoveryPath)) throw new InvalidOperationException("Finalize o ajuste em andamento antes de iniciar o modo para jogos.");
            var physical = DisplayLayout.ReferenceSize(display);
            if (width < 640 || height < 480 || width > physical[0] || height > physical[1] || (game != null && width == physical[0])) throw new InvalidOperationException("Escolha uma área menor que a tela física para este ajuste.");
            var nativeLayout = display.Vendor == "NVIDIA" ? null : DisplayLayout.Left(display, physical[0], physical[1]);
            state = new GameRecovery { Token = Guid.NewGuid().ToString("N"), Device = display.Device, MonitorId = display.MonitorId, Layout = DisplayLayout.Capture(), WorkArea = GameWindows.WorkArea(display.Device), Window = game == null ? null : GameWindows.Capture(game), DeadlineUtcTicks = DateTime.UtcNow.AddSeconds(20).Ticks,
                Target = new WindowRect { Left = display.Mode.X, Top = display.Mode.Y, Right = display.Mode.X + width, Bottom = display.Mode.Y + height } };
            Storage.Write(RecoveryPath, state);
            stop = new EventWaitHandle(false, EventResetMode.ManualReset, "Local\\TelaUtil.Game.Stop." + state.Token);
            gate = new Mutex(false, "Local\\TelaUtil.Game.Gate." + state.Token);
            try {
                using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset, "Local\\TelaUtil.Game.Ready." + state.Token)) {
                    guard = Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "--game-guard " + Process.GetCurrentProcess().Id + " " + state.Token) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden });
                    if (!ready.WaitOne(5000)) throw new InvalidOperationException("A restauração automática do modo para jogos não iniciou.");
                }
                if (nativeLayout == null) DisplayLayout.UseFullDesktop(display, physical);
                else DisplayLayout.Apply(nativeLayout, false);
                var work = GameWindows.WorkArea(display.Device);
                work.Left = Math.Max(work.Left, state.Target.Left); work.Top = Math.Max(work.Top, state.Target.Top);
                work.Right = Math.Min(work.Right, state.Target.Right); work.Bottom = Math.Min(work.Bottom, state.Target.Bottom);
                state.WorkingTarget = work; Storage.Write(RecoveryPath, state);
                GameWindows.SetWorkArea(work);
                if (!GameWindows.SameRect(GameWindows.WorkArea(state.Device), work))
                    throw new InvalidOperationException("O Windows não aplicou a área útil solicitada ao monitor.");
                if (state.Window != null) {
                    GameWindows.Fit(state.Window, state.Target);
                    GameWindows.UpdateGameOrder(state.Window, Native.GetForegroundWindow());
                }
                unsuccessfulFits = 0;
            } catch { Stop(); throw; }
        }
        static void Enter(Mutex mutex) { try { mutex.WaitOne(); } catch (AbandonedMutexException) { } }
        public void Keep()
        {
            if (!Active) throw new InvalidOperationException("O modo para jogos não está ativo.");
            Enter(gate);
            try {
                if (!File.Exists(RecoveryPath) || guard == null || guard.HasExited || (Pending && DateTime.UtcNow.Ticks >= state.DeadlineUtcTicks)) throw new InvalidOperationException("O teste para jogos expirou.");
                if (!GameWindows.SameRect(GameWindows.WorkArea(state.Device), state.WorkingTarget)) throw new InvalidOperationException("A área útil mudou durante o teste.");
                if (state.Window != null && !GameWindows.SameRect(GameWindows.ClientBounds(state.Window), state.Target)) throw new InvalidOperationException("O jogo ainda não aceitou a área escolhida. Use o modo Janela nas configurações dele.");
                state.DeadlineUtcTicks = 0; Storage.Write(RecoveryPath, state);
            } finally { gate.ReleaseMutex(); }
        }
        public bool Maintain()
        {
            if (!Active) return false;
            if (!File.Exists(RecoveryPath) || (state.Window != null && !GameWindows.Matches(state.Window))) { Stop(); return false; }
            if (!GameWindows.SameRect(GameWindows.WorkArea(state.Device), state.WorkingTarget)) GameWindows.SetWorkArea(state.WorkingTarget);
            if (state.Window == null) return true;
            GameWindows.UpdateGameOrder(state.Window, Native.GetForegroundWindow());
            if (GameWindows.IsMinimized(state.Window)) return true;
            if (!GameWindows.SameRect(GameWindows.ClientBounds(state.Window), state.Target)) {
                if (++unsuccessfulFits > 8) throw new InvalidOperationException("O jogo está substituindo a posição da janela. Selecione Janela dentro dele e tente novamente.");
                GameWindows.Fit(state.Window, state.Target);
            } else unsuccessfulFits = 0;
            return true;
        }
        public static void Restore(GameRecovery recovery)
        {
            bool connected = Native.Displays().Any(d => d.Device == recovery.Device && d.MonitorId == recovery.MonitorId);
            if (!connected) throw new InvalidOperationException("Reconecte o monitor para restaurar o modo para jogos.");
            DisplayLayout.Apply(recovery.Layout, false);
            GameWindows.SetWorkArea(recovery.WorkArea);
            try { if (recovery.Window != null) GameWindows.Restore(recovery.Window); }
            catch (Exception ex) { Storage.Log("Desktop restaurado; não foi possível restaurar a moldura do jogo: " + ex.Message); }
        }
        public void Stop()
        {
            if (!Active) return;
            Enter(gate);
            try {
                if (File.Exists(RecoveryPath)) Restore(state);
                stop.Set();
                if (File.Exists(RecoveryPath)) File.Delete(RecoveryPath);
            } finally { gate.ReleaseMutex(); }
            if (guard != null && !guard.HasExited && !guard.WaitForExit(3000)) throw new InvalidOperationException("Aguarde a restauração do modo para jogos.");
            if (guard != null) guard.Dispose(); stop.Dispose(); gate.Dispose();
            guard = null; stop = null; gate = null; state = null;
        }
        public static int RunGuard(int parentId, string token)
        {
            try {
                using (var stop = EventWaitHandle.OpenExisting("Local\\TelaUtil.Game.Stop." + token))
                using (var ready = EventWaitHandle.OpenExisting("Local\\TelaUtil.Game.Ready." + token))
                using (var gate = Mutex.OpenExisting("Local\\TelaUtil.Game.Gate." + token))
                using (var parent = Process.GetProcessById(parentId)) {
                    ready.Set();
                    while (!stop.WaitOne(250)) {
                        if (!File.Exists(RecoveryPath)) return 0;
                        var r = Storage.Read<GameRecovery>(RecoveryPath); if (r.Token != token) return 0;
                        if (!parent.HasExited && (r.Window == null || GameWindows.Matches(r.Window)) && (r.DeadlineUtcTicks == 0 || DateTime.UtcNow.Ticks < r.DeadlineUtcTicks)) continue;
                        int acquired;
                        try { acquired = WaitHandle.WaitAny(new WaitHandle[] { stop, gate }); } catch (AbandonedMutexException) { acquired = 1; }
                        if (acquired == 0) return 0;
                        try {
                            if (stop.WaitOne(0) || !File.Exists(RecoveryPath)) return 0;
                            r = Storage.Read<GameRecovery>(RecoveryPath);
                            if (!parent.HasExited && (r.Window == null || GameWindows.Matches(r.Window)) && (r.DeadlineUtcTicks == 0 || DateTime.UtcNow.Ticks < r.DeadlineUtcTicks)) continue;
                            Restore(r); File.Delete(RecoveryPath); Storage.Log("Modo para jogos restaurado pelo processo de proteção."); return 0;
                        } finally { gate.ReleaseMutex(); }
                    }
                }
                return 0;
            } catch (Exception ex) { Storage.Log("Proteção de jogo: " + ex); return 1; }
        }
        public void Dispose() { if (Active) Stop(); }
    }
}
