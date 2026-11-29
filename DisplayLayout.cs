using System;
using System.Runtime.InteropServices;

namespace TelaUtil
{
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
        public static void Apply(LayoutSnapshot snapshot, bool save, bool validateOnly = false)
        {
            if (snapshot.Paths.Length != snapshot.PathCount * 72 || snapshot.Modes.Length != snapshot.ModeCount * 64) throw new InvalidOperationException("Snapshot de monitores inválido.");
            IntPtr pp = Marshal.AllocHGlobal(snapshot.Paths.Length), mm = Marshal.AllocHGlobal(snapshot.Modes.Length);
            try {
                Marshal.Copy(snapshot.Paths, 0, pp, snapshot.Paths.Length); Marshal.Copy(snapshot.Modes, 0, mm, snapshot.Modes.Length);
                Check(SetDisplayConfig(snapshot.PathCount, pp, snapshot.ModeCount, mm, UseConfig | (validateOnly ? 0x40u : 0x80u) | (save && !validateOnly ? 0x200u : 0)), "O Windows recusou o posicionamento da imagem");
            } finally { Marshal.FreeHGlobal(pp); Marshal.FreeHGlobal(mm); }
        }
        static int Read(byte[] bytes, int offset) { return BitConverter.ToInt32(bytes, offset); }
        static void Write(byte[] bytes, int offset, int value) { Buffer.BlockCopy(BitConverter.GetBytes(value), 0, bytes, offset, 4); }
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
        public static LayoutSnapshot Left(Display display, int width, int height)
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
            Apply(snapshot, false, true);
            return snapshot;
        }
        public static int[] ReferenceSize(Display display)
        {
            var snapshot = Capture(); int p = FindPath(snapshot, display) * 72;
            if (Read(snapshot.Paths, p + 40) != 1) return new[] { (int)display.Mode.Width, (int)display.Mode.Height };
            int target = (int)((uint)Read(snapshot.Paths, p + 32) >> 16);
            if (target >= snapshot.ModeCount) throw new InvalidOperationException("Sinal físico do monitor não identificado.");
            return new[] { Read(snapshot.Modes, target * 64 + 40), Read(snapshot.Modes, target * 64 + 44) };
        }
        public static bool IsLeft(Display display, int width, int height)
        {
            var snapshot = Capture(); int p = FindPath(snapshot, display) * 72;
            int source = (int)((uint)Read(snapshot.Paths, p + 12) >> 16) * 64;
            int image = (Read(snapshot.Paths, p + 32) & 65535) * 64;
            if (image / 64 >= snapshot.ModeCount) return false;
            return Read(snapshot.Modes, source + 16) == width && Read(snapshot.Modes, source + 20) == height && Read(snapshot.Modes, image + 24) == 0 && Read(snapshot.Modes, image + 28) == 0 && Read(snapshot.Modes, image + 32) == width && Read(snapshot.Modes, image + 36) == height;
        }
    }
}
