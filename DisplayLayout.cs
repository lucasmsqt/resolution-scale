using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace TelaUtil
{
    public sealed class LayoutRejectedException : InvalidOperationException
    {
        public LayoutRejectedException(string message) : base(message) { }
    }
    public sealed class LayoutSnapshot
    {
        public uint PathCount { get; set; }
        public uint ModeCount { get; set; }
        public byte[] Paths { get; set; }
        public byte[] Modes { get; set; }
    }
    public static class DisplayLayout
    {
        const uint QueryFlags = 0x12; // Active paths + virtual-mode awareness.
        const uint UseConfig = 0x8020;
        [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
        [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint paths, IntPtr pathData, ref uint modes, IntPtr modeData, IntPtr topology);
        [DllImport("user32.dll")] static extern int SetDisplayConfig(uint paths, IntPtr pathData, uint modes, IntPtr modeData, uint flags);
        [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo([In, Out] byte[] packet);
        static void Check(int result, string operation) { if (result != 0) throw new InvalidOperationException(operation + " (Windows " + result + ")."); }
        public static LayoutSnapshot Capture()
        {
            for (int attempt = 0; attempt < 4; attempt++) {
                uint paths, modes;
                Check(GetDisplayConfigBufferSizes(QueryFlags, out paths, out modes), "Falha ao ler a configuração dos monitores");
                if (paths == 0 || paths > 64 || modes > 1024) throw new InvalidOperationException("Configuração de monitores inválida.");
                IntPtr pp = Marshal.AllocHGlobal((int)paths * 72), mm = Marshal.AllocHGlobal((int)modes * 64);
                try {
                    int result = QueryDisplayConfig(QueryFlags, ref paths, pp, ref modes, mm, IntPtr.Zero);
                    if (result == 122) continue;
                    Check(result, "Falha ao consultar os monitores");
                    var snapshot = new LayoutSnapshot { PathCount = paths, ModeCount = modes, Paths = new byte[paths * 72], Modes = new byte[modes * 64] };
                    Marshal.Copy(pp, snapshot.Paths, 0, snapshot.Paths.Length); Marshal.Copy(mm, snapshot.Modes, 0, snapshot.Modes.Length);
                    return snapshot;
                } finally { Marshal.FreeHGlobal(pp); Marshal.FreeHGlobal(mm); }
            }
            throw new InvalidOperationException("A configuração dos monitores está mudando. Tente novamente.");
        }
        public static void Apply(LayoutSnapshot snapshot, bool save, bool validateOnly = false, bool allowChanges = false, bool forceModeSet = false)
        {
            if (snapshot.Paths.Length != snapshot.PathCount * 72 || snapshot.Modes.Length != snapshot.ModeCount * 64) throw new InvalidOperationException("Snapshot de monitores inválido.");
            IntPtr pp = Marshal.AllocHGlobal(snapshot.Paths.Length), mm = Marshal.AllocHGlobal(snapshot.Modes.Length);
            try {
                Marshal.Copy(snapshot.Paths, 0, pp, snapshot.Paths.Length); Marshal.Copy(snapshot.Modes, 0, mm, snapshot.Modes.Length);
                uint flags = UseConfig | (validateOnly ? 0x40u : 0x80u) | (save && !validateOnly ? 0x200u : 0);
                if (forceModeSet && !validateOnly) flags |= 0x100; // SDC_NO_OPTIMIZATION
                int result = SetDisplayConfig(snapshot.PathCount, pp, snapshot.ModeCount, mm, flags | (allowChanges ? 0x400u : 0));
                if (result == 31 || result == 50 || result == 87 || result == 1610)
                    throw new LayoutRejectedException("O Windows recusou o posicionamento da imagem (Windows " + result + ").");
                Check(result, "O Windows recusou o posicionamento da imagem");
            } finally { Marshal.FreeHGlobal(pp); Marshal.FreeHGlobal(mm); }
        }
        static int Read(byte[] bytes, int offset) { return BitConverter.ToInt32(bytes, offset); }
        static void Write(byte[] bytes, int offset, int value) { Buffer.BlockCopy(BitConverter.GetBytes(value), 0, bytes, offset, 4); }
        // A CCD adapter LUID is local to a Windows session. Only rebind a single
        // path after the caller has matched the monitor's persistent identity.
        internal static LayoutSnapshot RebindAdapter(LayoutSnapshot saved, LayoutSnapshot live)
        {
            if (saved == null || saved.PathCount != 1 || live.PathCount != 1) return saved;
            var oldPath = saved.Paths;
            var newPath = live.Paths;
            long previous = BitConverter.ToInt64(oldPath, 0), current = BitConverter.ToInt64(newPath, 0);
            if (previous == current || BitConverter.ToInt64(oldPath, 20) != previous || BitConverter.ToInt64(newPath, 20) != current
                || Read(oldPath, 8) != Read(newPath, 8) || Read(oldPath, 28) != Read(newPath, 28)) return saved;
            var paths = (byte[])oldPath.Clone();
            var modes = (byte[])saved.Modes.Clone();
            for (int i = 0; i < saved.ModeCount; i++) {
                int offset = i * 64 + 8;
                if (BitConverter.ToInt64(modes, offset) != previous) return saved;
                Buffer.BlockCopy(newPath, 0, modes, offset, 8);
            }
            Buffer.BlockCopy(newPath, 0, paths, 0, 8);
            Buffer.BlockCopy(newPath, 20, paths, 20, 8);
            return new LayoutSnapshot { PathCount = saved.PathCount, ModeCount = saved.ModeCount, Paths = paths, Modes = modes };
        }
        static int FindPath(LayoutSnapshot snapshot, Display display)
        {
            for (int p = 0; p < snapshot.PathCount; p++) {
                int offset = p * 72;
                if ((Read(snapshot.Paths, offset + 68) & 8) == 0) continue;
                int index = (int)((uint)Read(snapshot.Paths, offset + 12) >> 16);
                if (index >= snapshot.ModeCount) continue;
                int mode = index * 64;
                if (Read(snapshot.Modes, mode) == 1 && Read(snapshot.Modes, mode + 28) == display.Mode.X && Read(snapshot.Modes, mode + 32) == display.Mode.Y) return p;
            }
            throw new InvalidOperationException("Este monitor não oferece posicionamento virtual do desktop.");
        }
        public static LayoutSnapshot Left(Display display, int width, int height, bool allowChanges = false)
        {
            var snapshot = Capture();
            int p = FindPath(snapshot, display) * 72;
            if (Read(snapshot.Paths, p + 40) != 1) throw new InvalidOperationException("Use a orientação Paisagem para posicionar a imagem.");
            int source = (int)((uint)Read(snapshot.Paths, p + 12) >> 16) * 64;
            int packedTarget = Read(snapshot.Paths, p + 32);
            int imageIndex = packedTarget & 65535, targetIndex = (int)((uint)packedTarget >> 16);
            if (imageIndex >= snapshot.ModeCount || targetIndex >= snapshot.ModeCount) throw new InvalidOperationException("O driver não informou a área física do monitor.");
            int image = imageIndex * 64, target = targetIndex * 64;
            int targetWidth = Read(snapshot.Modes, target + 40), targetHeight = Read(snapshot.Modes, target + 44);
            if (width < 640 || height < 480 || width > targetWidth || height > targetHeight) throw new InvalidOperationException("O tamanho escolhido não cabe no sinal físico atual (" + targetWidth + " × " + targetHeight + "). Restaure a resolução nativa primeiro.");
            Write(snapshot.Modes, source + 16, width); Write(snapshot.Modes, source + 20, height);
            Write(snapshot.Modes, image + 16, targetWidth); Write(snapshot.Modes, image + 20, targetHeight);
            Write(snapshot.Modes, image + 24, 0); Write(snapshot.Modes, image + 28, 0);
            Write(snapshot.Modes, image + 32, width); Write(snapshot.Modes, image + 36, height);
            Write(snapshot.Modes, image + 40, 0); Write(snapshot.Modes, image + 44, 0);
            Write(snapshot.Modes, image + 48, width); Write(snapshot.Modes, image + 52, height);
            Write(snapshot.Paths, p + 44, 1); // Identity for the full physical path.
            Apply(snapshot, false, true, allowChanges);
            return snapshot;
        }
        public static int[] ReferenceSize(Display display)
        {
            var snapshot = Capture(); int p = FindPath(snapshot, display) * 72;
            if (Read(snapshot.Paths, p + 40) != 1) return new[] { (int)display.Mode.Width, (int)display.Mode.Height };
            if (display.Vendor == "NVIDIA") {
                // DISPLAYCONFIG_TARGET_PREFERRED_MODE reports panel size even during a custom mode.
                var packet = PreferredMode(snapshot, p);
                int width = Read(packet, 20), height = Read(packet, 24);
                if (width <= 0 || height <= 0) throw new InvalidOperationException("O monitor não informou sua resolução nativa.");
                return new[] { width, height };
            }
            int target = (int)((uint)Read(snapshot.Paths, p + 32) >> 16);
            if (target >= snapshot.ModeCount) throw new InvalidOperationException("Sinal físico do monitor não identificado.");
            return new[] { Read(snapshot.Modes, target * 64 + 40), Read(snapshot.Modes, target * 64 + 44) };
        }
        static byte[] PreferredMode(LayoutSnapshot snapshot, int path)
        {
            var packet = new byte[80]; // DISPLAYCONFIG_TARGET_PREFERRED_MODE
            Write(packet, 0, 3); Write(packet, 4, packet.Length);
            Buffer.BlockCopy(snapshot.Paths, path + 20, packet, 8, 12);
            Check(DisplayConfigGetDeviceInfo(packet), "Falha ao consultar a resolução nativa do monitor");
            return packet;
        }
        internal static LayoutSnapshot PreferredRefresh(Display display, int width, int height, int hz)
        {
            if (display.Vendor != "NVIDIA" || display.Mode.Width != width || display.Mode.Height != height) return null;
            var snapshot = Capture();
            if (snapshot.PathCount != 1) return null;
            int p = FindPath(snapshot, display) * 72;
            int target = (int)((uint)Read(snapshot.Paths, p + 32) >> 16);
            if (target >= snapshot.ModeCount || Read(snapshot.Modes, target * 64) != 2) return null;
            var preferred = PreferredMode(snapshot, p);
            int signal = target * 64 + 16;
            uint denominator = BitConverter.ToUInt32(preferred, 52);
            if (denominator == 0 || !SameSignalRate(hz, (double)BitConverter.ToUInt32(preferred, 48) / denominator)
                || Read(snapshot.Modes, signal + 24) != Read(preferred, 56) || Read(snapshot.Modes, signal + 28) != Read(preferred, 60)
                || Read(snapshot.Modes, signal + 44) != Read(preferred, 76)) return null;
            // Keep the desktop image and source mode. Replace only the target timing and path refresh.
            Buffer.BlockCopy(preferred, 32, snapshot.Modes, signal, 48);
            Buffer.BlockCopy(preferred, 48, snapshot.Paths, p + 48, 8);
            return snapshot;
        }
        internal static void VerifyRefresh(Display display, int width, int height, int hz)
        {
            double rate = 0;
            for (int i = 0; i < 12; i++) {
                var current = Native.Current(display.Device);
                rate = SignalHz(Capture(), display);
                if (current.Width == width && current.Height == height && SameSignalRate(hz, rate)) return;
                if (i < 11) Thread.Sleep(100);
            }
            throw new InvalidOperationException("O Windows não confirmou " + width + " × " + height + " a " + hz + " Hz. Frequência física lida: " + rate.ToString("0.###") + " Hz.");
        }
        public static bool IsLeft(Display display, int width, int height)
        {
            return IsLeft(display, width, height, ReferenceSize(display));
        }
        internal static bool IsLeft(Display display, int width, int height, int[] panel)
        {
            var snapshot = Capture(); int p = FindPath(snapshot, display) * 72;
            return MatchesLeft(snapshot, p, width, height, panel[0], panel[1]);
        }
        internal static double SignalHz(LayoutSnapshot snapshot, Display display)
        {
            int p = FindPath(snapshot, display) * 72;
            int target = (int)((uint)Read(snapshot.Paths, p + 32) >> 16);
            if (target < snapshot.ModeCount) {
                int offset = target * 64;
                uint numerator = BitConverter.ToUInt32(snapshot.Modes, offset + 32), denominator = BitConverter.ToUInt32(snapshot.Modes, offset + 36);
                if (numerator != 0 && denominator != 0) return (double)numerator / denominator;
            }
            uint n = BitConverter.ToUInt32(snapshot.Paths, p + 48), d = BitConverter.ToUInt32(snapshot.Paths, p + 52);
            if (n != 0 && d != 0) return (double)n / d;
            throw new InvalidOperationException("O Windows não informou a frequência física do sinal.");
        }
        internal static bool SameSignalRate(double original, double actual)
        {
            // Windows can expose a nominal rate or its 1000/1001 equivalent.
            return Math.Abs(original - actual) <= Math.Max(original, actual) * 0.0011;
        }
        internal static void VerifyLeft(Display display, int width, int height, int[] panel, double expectedHz)
        {
            Nvidia nv = null;
            uint id = 0;
            try {
                if (display.Vendor == "NVIDIA") {
                    try { nv = new Nvidia(); id = nv.DisplayId(display.Device); }
                    catch (InvalidOperationException ex) { Storage.Log("Consulta da saída NVIDIA indisponível: " + ex.Message); }
                }
                string actual = "";
                for (int attempt = 0; attempt < 12; attempt++) {
                    var snapshot = Capture();
                    int p = FindPath(snapshot, display) * 72;
                    var mode = Native.Current(display.Device);
                    double hz = SignalHz(snapshot, display);
                    var gpu = nv == null || id == 0 ? null : nv.ReadScanout(id);
                    bool ccd = MatchesLeft(snapshot, p, width, height, panel[0], panel[1]);
                    bool left = ccd;
                    if (gpu.HasValue) {
                        var scan = gpu.Value;
                        // The GPU can scan out the small desktop directly, or scan the entire
                        // panel 1:1 after Windows has composed the small desktop onto it.
                        left = scan.Outputs(width, height, panel[0], panel[1]) ||
                            (ccd && scan.PanelWidth == panel[0] && scan.PanelHeight == panel[1]
                            && scan.Source.Width == panel[0] && scan.Source.Height == panel[1]
                            && scan.Output.X == 0 && scan.Output.Y == 0 && scan.Output.Width == panel[0] && scan.Output.Height == panel[1]);
                    }
                    if (mode.Width == width && mode.Height == height && left && SameSignalRate(expectedHz, hz)) return;
                    actual = "Desktop " + mode.Width + " × " + mode.Height + " a " + hz.ToString("0.###") + " Hz."
                        + (gpu.HasValue ? " Saída NVIDIA " + gpu.Value.Output + " em um sinal de " + gpu.Value.PanelWidth + " × " + gpu.Value.PanelHeight + "." : "")
                        + " Região esquerda confirmada pelo Windows: " + (ccd ? "sim." : "não.");
                    if (attempt < 11) Thread.Sleep(100);
                }
                throw new LayoutRejectedException("Solicitado " + width + " × " + height + " à esquerda a " + expectedHz.ToString("0.###") + " Hz. " + actual);
            } finally { if (nv != null) nv.Dispose(); }
        }
        internal static bool MatchesLeft(LayoutSnapshot snapshot, int p, int width, int height, int panelWidth, int panelHeight)
        {
            int source = (int)((uint)Read(snapshot.Paths, p + 12) >> 16) * 64;
            int image = (Read(snapshot.Paths, p + 32) & 65535) * 64;
            int target = (int)((uint)Read(snapshot.Paths, p + 32) >> 16) * 64;
            if (source / 64 >= snapshot.ModeCount || image / 64 >= snapshot.ModeCount || target / 64 >= snapshot.ModeCount) return false;
            return Read(snapshot.Modes, source) == 1 && Read(snapshot.Modes, target) == 2 && Read(snapshot.Modes, image) == 3
                && Read(snapshot.Modes, target + 40) == panelWidth && Read(snapshot.Modes, target + 44) == panelHeight
                && Read(snapshot.Modes, image + 16) == panelWidth && Read(snapshot.Modes, image + 20) == panelHeight
                && Read(snapshot.Modes, source + 16) == width && Read(snapshot.Modes, source + 20) == height
                && Read(snapshot.Modes, image + 24) == 0 && Read(snapshot.Modes, image + 28) == 0
                && Read(snapshot.Modes, image + 32) == width && Read(snapshot.Modes, image + 36) == height
                && Read(snapshot.Modes, image + 40) == 0 && Read(snapshot.Modes, image + 44) == 0
                && Read(snapshot.Modes, image + 48) == width && Read(snapshot.Modes, image + 52) == height;
        }
        internal static void UseFullDesktop(Display display, int[] panel)
        {
            var current = Native.Current(display.Device);
            if (current.Width == panel[0] && current.Height == panel[1] && IsLeft(display, panel[0], panel[1])) return;
            var mode = Native.Find(display.Device, panel[0], panel[1], (int)current.Frequency);
            if (!mode.HasValue) throw new InvalidOperationException("A resolução nativa do painel não está disponível na frequência atual.");
            Native.Apply(display.Device, mode.Value, false);
            if (!IsLeft(display, panel[0], panel[1]))
                throw new InvalidOperationException("O Windows não confirmou o sinal nativo do monitor.");
        }
    }
}
