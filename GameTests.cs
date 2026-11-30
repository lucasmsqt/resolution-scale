using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using TelaUtil;

class GameTests
{
    static void Assert(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); Console.WriteLine("PASS: " + name); }
    static void Wait(Func<bool> condition)
    {
        var time = Stopwatch.StartNew();
        while (!condition()) { Application.DoEvents(); if (time.ElapsedMilliseconds > 7000) throw new Exception("Timed out waiting for test window or guard"); Thread.Sleep(30); }
    }
    [STAThread]
    static int Main(string[] args)
    {
        Native.SetProcessDPIAware();
        if (args.Length == 3 && args[0] == "--game-guard") return GameMode.RunGuard(int.Parse(args[1]), args[2]);
        try {
            bool testSession = args.Length == 1 && args[0] == "--session";
            if (testSession && (File.Exists(Storage.RecoveryPath) || File.Exists(GameMode.RecoveryPath))) throw new Exception("Finish the active display/game trial before testing.");
            var display = Native.Displays()[0]; var before = Native.Current(display.Device); var work = GameWindows.WorkArea(display.Device);
            using (var form = new Form { Text = "Tela Útil · verificação de janela", Width = 900, Height = 650, Left = 40, Top = 60, StartPosition = FormStartPosition.Manual, BackColor = Color.FromArgb(15, 32, 42) }) {
                form.Show(); Application.DoEvents();
                var candidate = GameWindows.Candidate(form.Handle, true);
                Assert(candidate != null, "Select the owned test window without touching a game");
                var snapshot = GameWindows.Capture(candidate); var original = GameWindows.ClientBounds(snapshot);
                var fitted = new WindowRect { Left = display.Mode.X, Top = display.Mode.Y, Right = display.Mode.X + 800, Bottom = display.Mode.Y + 600 };
                try {
                    GameWindows.Fit(snapshot, fitted); Wait(() => GameWindows.SameRect(GameWindows.ClientBounds(snapshot), fitted));
                    Assert(true, "Window client area fits the exact requested position and size without borders");
                    using (var other = new Form { Text = "Focus test" }) {
                        GameWindows.UpdateGameOrder(snapshot, form.Handle);
                        Assert((GameWindows.Capture(candidate).ExtendedStyle & 8) != 0 && GameWindows.SameRect(GameWindows.ClientBounds(snapshot), fitted), "Foreground game becomes topmost at the requested size");
                        GameWindows.UpdateGameOrder(snapshot, other.Handle);
                        Assert((GameWindows.Capture(candidate).ExtendedStyle & 8) == 0, "Another foreground window releases the game's topmost state");
                        GameWindows.UpdateGameOrder(snapshot, form.Handle);
                    }
                } finally { GameWindows.Restore(snapshot); Application.DoEvents(); }
                Wait(() => GameWindows.SameRect(GameWindows.ClientBounds(snapshot), original));
                Assert((GameWindows.Capture(candidate).ExtendedStyle & 8) == (snapshot.ExtendedStyle & 8), "Restore resets the original topmost state");
                Assert(GameWindows.Capture(candidate).Style == snapshot.Style, "Original window frame and client bounds restored");
                var invalid = GameWindows.Capture(candidate); invalid.ProcessCreated++;
                bool rejected = false;
                try { GameWindows.Fit(invalid, fitted); } catch (InvalidOperationException) { rejected = true; }
                Assert(rejected && GameWindows.SameRect(GameWindows.ClientBounds(snapshot), original), "Process identity mismatch cannot move a reused window handle");
                if (testSession) {
                    var physical = DisplayLayout.ReferenceSize(display);
                    int width = Math.Min((int)before.Width, physical[0] - 384), height = Math.Min((int)before.Height, physical[1]);
                    for (int expire = 0; expire < 2; expire++) using (var mode = new GameMode()) {
                        mode.Begin(display, width, height, candidate);
                        var state = Storage.Read<GameRecovery>(GameMode.RecoveryPath);
                        Wait(() => GameWindows.SameRect(GameWindows.ClientBounds(state.Window), state.Target));
                        Assert(Native.Current(display.Device).Width == physical[0], "Game session uses the full physical desktop before placing the smaller game window");
                        Wait(delegate { mode.Maintain(); return GameWindows.WorkArea(display.Device).Right <= state.Target.Right; });
                        Assert(true, "Maximized programs stay inside the usable area during game mode");
                        if (expire == 0) { mode.Keep(); Assert(mode.Active && !mode.Pending, "Confirmed game session remains active"); }
                        else {
                            state.DeadlineUtcTicks = DateTime.UtcNow.AddSeconds(-1).Ticks; Storage.Write(GameMode.RecoveryPath, state);
                            Wait(() => !File.Exists(GameMode.RecoveryPath));
                            Assert(true, "Independent guard restores an expired game session");
                        }
                        mode.Stop();
                        var restored = GameWindows.ClientBounds(snapshot);
                        Console.WriteLine("Restore bounds: original {0},{1} {2}x{3}; actual {4},{5} {6}x{7}",original.Left,original.Top,original.Width,original.Height,restored.Left,restored.Top,restored.Width,restored.Height);
                        Wait(() => GameWindows.SameRect(GameWindows.ClientBounds(snapshot), original));
                        Assert(!File.Exists(GameMode.RecoveryPath) && Native.Current(display.Device).Width == before.Width && GameWindows.SameRect(GameWindows.WorkArea(display.Device), work), "Game frame, desktop width, work area and recovery state restored");
                    }
                    using (var mode = new GameMode()) {
                        mode.BeginWorkArea(display, width, height);
                        Assert(mode.WorkAreaOnly && mode.Maintain(), "Work area trial runs independently of a game window");
                        var state = Storage.Read<GameRecovery>(GameMode.RecoveryPath);
                        Assert(state.Window == null && GameWindows.SameRect(GameWindows.WorkArea(display.Device), state.WorkingTarget), "Left work area confirmed by Windows");
                        mode.Keep(); mode.Stop();
                        Assert(GameWindows.SameRect(GameWindows.WorkArea(display.Device), work) && Native.Current(display.Device).Width == before.Width, "Original work area and desktop restored");
                    }
                }
                form.Close();
            }
            Console.WriteLine("Game window checks passed; no running game was modified by these tests."); return 0;
        } catch (Exception ex) { Console.WriteLine(ex); return 1; }
    }
}
