using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace TelaUtil
{
    [StructLayout(LayoutKind.Sequential)]
    public struct WindowRect
    {
        public int Left, Top, Right, Bottom;
        public int Width { get { return Right - Left; } }
        public int Height { get { return Bottom - Top; } }
    }
    [StructLayout(LayoutKind.Sequential)] public struct WindowPoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    public struct WindowPlacement
    {
        public int Length, Flags, ShowCommand;
        public WindowPoint Minimum, Maximum;
        public WindowRect Normal;
    }
    public sealed class GameCandidate
    {
        public long Handle { get; set; }
        public uint ProcessId { get; set; }
        public string Title { get; set; }
        public override string ToString() { return Title; }
    }
    public sealed class GameWindowSnapshot
    {
        public long Handle { get; set; }
        public uint ProcessId { get; set; }
        public long ProcessCreated { get; set; }
        public string ClassName { get; set; }
        public long Style { get; set; }
        public long ExtendedStyle { get; set; }
        public WindowPlacement Placement { get; set; }
        public WindowRect OuterBounds { get; set; }
    }
    public static class GameWindows
    {
        const long WsExTopmost = 0x8;

        static void SetTopmost(IntPtr h, bool topmost)
        {
            if (((GetWindowLongPtr(h, -20).ToInt64() & WsExTopmost) != 0) == topmost) return;
            const uint noSizeMoveActivateOrOwnerOrder = 0x1 | 0x2 | 0x10 | 0x200;
            if (!SetWindowPos(h, new IntPtr(topmost ? -1 : -2), 0, 0, 0, 0, noSizeMoveActivateOrOwnerOrder))
                throw Error("ajustar a ordem das janelas");
        }

        public static void UpdateGameOrder(GameWindowSnapshot window, IntPtr foreground)
        {
            if (!Matches(window)) return;
            var h = new IntPtr(window.Handle);
            SetTopmost(h, (window.ExtendedStyle & WsExTopmost) != 0 || (foreground == h && !IsIconic(h)));
        }

        delegate bool EnumCallback(IntPtr hwnd, IntPtr data);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct MonitorInfo
        {
            public int Size;
            public WindowRect Bounds, WorkArea;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
        }
        delegate bool MonitorCallback(IntPtr monitor, IntPtr dc, IntPtr bounds, IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumCallback callback, IntPtr data);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint command);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint process);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder text, int size);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder text, int size);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)] static extern IntPtr GetWindowLongPtr(IntPtr h, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)] static extern IntPtr SetWindowLongPtr(IntPtr h, int index, IntPtr value);
        [DllImport("kernel32.dll")] static extern void SetLastError(uint error);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, uint process);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetProcessTimes(IntPtr process, out long created, out long exited, out long kernel, out long user);
        [DllImport("user32.dll", SetLastError = true)] static extern bool GetWindowPlacement(IntPtr h, ref WindowPlacement placement);
        [DllImport("user32.dll", SetLastError = true)] static extern bool SetWindowPlacement(IntPtr h, ref WindowPlacement placement);
        [DllImport("user32.dll", SetLastError = true)] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h, int command);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out WindowRect rect);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out WindowRect rect);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref WindowPoint point);
        [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorCallback callback, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll", SetLastError = true)] static extern bool SystemParametersInfo(uint action, uint param, ref WindowRect rect, uint flags);
        static string Class(IntPtr h) { var text = new StringBuilder(256); GetClassName(h, text, text.Capacity); return text.ToString(); }
        static long Created(uint process)
        {
            IntPtr handle = OpenProcess(0x1000, false, process);
            if (handle == IntPtr.Zero) throw Error("ler o processo do jogo");
            try { long c, e, k, u; if (!GetProcessTimes(handle, out c, out e, out k, out u)) throw Error("identificar o processo do jogo"); return c; }
            finally { CloseHandle(handle); }
        }
        static Exception Error(string action)
        {
            int code = Marshal.GetLastWin32Error();
            return new InvalidOperationException("O Windows não permitiu " + action + " (" + code + ")." + (code == 5 ? " Se o jogo estiver elevado, abra o Tela Útil com o mesmo nível de permissão." : ""));
        }
        public static GameCandidate Candidate(IntPtr h, bool allowOwnProcess = false)
        {
            uint process;
            if (!IsWindow(h) || !IsWindowVisible(h) || GetWindow(h, 4) != IntPtr.Zero || GetWindowThreadProcessId(h, out process) == 0) return null;
            if (!allowOwnProcess && process == Process.GetCurrentProcess().Id) return null;
            string cls = Class(h);
            if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd") return null;
            var title = new StringBuilder(512); GetWindowText(h, title, title.Capacity);
            if (string.IsNullOrWhiteSpace(title.ToString())) return null;
            return new GameCandidate { Handle = h.ToInt64(), ProcessId = process, Title = title.ToString().Trim() };
        }
        public static List<GameCandidate> List()
        {
            var result = new List<GameCandidate>();
            EnumCallback callback = delegate(IntPtr h, IntPtr unused) { var item = Candidate(h); if (item != null) result.Add(item); return true; };
            EnumWindows(callback, IntPtr.Zero);
            result.Sort((a, b) => string.Compare(a.Title, b.Title, StringComparison.CurrentCultureIgnoreCase)); return result;
        }
        public static GameWindowSnapshot Capture(GameCandidate candidate)
        {
            var h = new IntPtr(candidate.Handle); uint process;
            GetWindowThreadProcessId(h, out process);
            if (!IsWindow(h) || process != candidate.ProcessId) throw new InvalidOperationException("A janela selecionada não está mais disponível.");
            var placement = new WindowPlacement { Length = Marshal.SizeOf(typeof(WindowPlacement)) };
            if (!GetWindowPlacement(h, ref placement)) throw Error("ler a posição do jogo");
            WindowRect outer; if (!GetWindowRect(h, out outer)) throw Error("ler o tamanho do jogo");
            return new GameWindowSnapshot { Handle = candidate.Handle, ProcessId = process, ProcessCreated = Created(process), ClassName = Class(h), Style = GetWindowLongPtr(h, -16).ToInt64(), ExtendedStyle = GetWindowLongPtr(h, -20).ToInt64(), Placement = placement, OuterBounds = outer };
        }
        public static bool Matches(GameWindowSnapshot window)
        {
            var h = new IntPtr(window.Handle); uint process;
            if (!IsWindow(h) || GetWindowThreadProcessId(h, out process) == 0 || process != window.ProcessId || Class(h) != window.ClassName) return false;
            try { return Created(process) == window.ProcessCreated; } catch { return false; }
        }
        static void SetStyle(IntPtr h, int index, long value)
        {
            SetLastError(0);
            IntPtr old = SetWindowLongPtr(h, index, new IntPtr(value));
            if (old == IntPtr.Zero && Marshal.GetLastWin32Error() != 0) throw Error("ajustar a moldura do jogo");
        }
        public static WindowRect ClientBounds(GameWindowSnapshot window)
        {
            if (!Matches(window)) throw new InvalidOperationException("A janela do jogo foi encerrada ou substituída.");
            var h = new IntPtr(window.Handle); WindowRect client; var point = new WindowPoint();
            if (!GetClientRect(h, out client) || !ClientToScreen(h, ref point)) throw Error("ler a área do jogo");
            return new WindowRect { Left = point.X, Top = point.Y, Right = point.X + client.Width, Bottom = point.Y + client.Height };
        }
        public static bool IsMinimized(GameWindowSnapshot window) { return IsIconic(new IntPtr(window.Handle)); }
        public static bool SameRect(WindowRect a, WindowRect b) { return a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom; }
        public static void Fit(GameWindowSnapshot window, WindowRect target)
        {
            if (!Matches(window)) throw new InvalidOperationException("A janela do jogo foi encerrada ou substituída.");
            if (target.Width < 640 || target.Height < 480) throw new InvalidOperationException("A área do jogo precisa ter pelo menos 640 × 480.");
            var h = new IntPtr(window.Handle);
            uint style = unchecked((uint)GetWindowLongPtr(h, -16).ToInt64());
            uint next = (style & ~(0x00C00000u | 0x00040000u | 0x00080000u | 0x00020000u | 0x00010000u)) | 0x80000000u;
            if (next != style) SetStyle(h, -16, next);
            uint extended = unchecked((uint)GetWindowLongPtr(h, -20).ToInt64());
            uint nextExtended = extended & ~(0x100u | 0x200u | 1u | 0x20000u);
            if (nextExtended != extended) SetStyle(h, -20, nextExtended);
            if (!SetWindowPos(h, IntPtr.Zero, target.Left, target.Top, target.Width, target.Height, 0x4 | 0x10 | 0x20 | 0x4000)) throw Error("posicionar o jogo");
        }
        public static void Restore(GameWindowSnapshot window)
        {
            if (!Matches(window)) return;
            var h = new IntPtr(window.Handle);
            SetTopmost(h, (window.ExtendedStyle & WsExTopmost) != 0);
            SetStyle(h, -16, window.Style); SetStyle(h, -20, window.ExtendedStyle);
            var placement = window.Placement;
            if (!SetWindowPlacement(h, ref placement)) throw Error("restaurar a posição anterior do jogo");
            if (placement.ShowCommand == 1 && window.OuterBounds.Width > 0) {
                var bounds = window.OuterBounds;
                SetWindowPos(h, IntPtr.Zero, bounds.Left, bounds.Top, bounds.Width, bounds.Height, 0x4 | 0x10 | 0x20 | 0x4000);
            } else SetWindowPos(h, IntPtr.Zero, 0, 0, 0, 0, 0x1 | 0x2 | 0x4 | 0x10 | 0x20 | 0x4000);
        }
        public static WindowRect WorkArea(string device)
        {
            WindowRect result = new WindowRect(); bool found = false;
            MonitorCallback callback = delegate(IntPtr h, IntPtr dc, IntPtr r, IntPtr data) {
                var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
                if (GetMonitorInfo(h, ref info) && info.Device == device) { result = info.WorkArea; found = true; }
                return true;
            };
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
            if (!found) throw new InvalidOperationException("O monitor selecionado foi desconectado."); return result;
        }
        public static void SetWorkArea(WindowRect rect)
        {
            if (!SystemParametersInfo(0x2F, 0, ref rect, 0)) throw Error("limitar a área de trabalho");
        }
    }
}
