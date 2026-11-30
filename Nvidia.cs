using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace TelaUtil
{
    // Public NVAPI ABI, revision 1 structures and R313 entry points. These APIs
    // predate Pascal (GTX 1070); availability is checked in the installed driver.
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    public struct NvTimingExtra
    {
        public uint Flags;
        public ushort LogicalHz;
        public uint HzTimes1000, Aspect;
        public ushort Repetition;
        public uint Status;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 40)] public byte[] Name;
    }
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    public struct NvTiming
    {
        public ushort HVisible, HBorder, HFrontPorch, HSyncWidth, HTotal;
        public byte HSyncPolarity;
        public ushort VVisible, VBorder, VFrontPorch, VSyncWidth, VTotal;
        public byte VSyncPolarity;
        public ushort Interlaced;
        public uint PixelClock;
        public NvTimingExtra Extra;
    }
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    public struct NvTimingFlags
    {
        // MSVC allocates separate NvU32 units before, inside and after the anonymous union.
        public uint InterlaceAndReserved;
        public uint TvFormatOrTimingId;
        public uint Scaling;
    }
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    public struct NvTimingInput
    {
        public uint Version, Width, Height;
        public float Hz;
        public NvTimingFlags Flags;
        public uint Type;
    }
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    public struct NvViewport { public float Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct NvScanRect
    {
        public int X, Y, Width, Height;
        public override string ToString() { return Width + " × " + Height + " em (" + X + ", " + Y + ")"; }
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct NvScanout
    {
        public uint Version;
        public NvScanRect Desktop, Source, Output;
        public uint PanelWidth, PanelHeight, CloneImportance, Rotation;
        internal bool Outputs(int w, int h, int panelWidth, int panelHeight)
        {
            return PanelWidth == panelWidth && PanelHeight == panelHeight && Desktop.Width == w && Desktop.Height == h
                && Source.Width == w && Source.Height == h && Source.X == Desktop.X && Source.Y == Desktop.Y
                && Output.X == 0 && Output.Y == 0 && Output.Width == w && Output.Height == h;
        }
    }
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    public struct NvCustomDisplay
    {
        public uint Version, Width, Height, Depth, ColorFormat;
        public NvViewport Partition;
        public float XRatio, YRatio;
        public NvTiming Timing;
        public uint Flags;
        public static NvCustomDisplay Empty()
        {
            var mode = new NvCustomDisplay { Version = Nvidia.Version<NvCustomDisplay>() };
            mode.Timing.Extra.Name = new byte[40];
            return mode;
        }
    }
    public sealed class NvidiaTarget
    {
        public uint DisplayId;
        public string GPU;
        public bool Supported;
    }
    public sealed class Nvidia : IDisposable
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate IntPtr Query(uint id);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int Simple();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Ansi)] internal delegate int DisplayIdByName([MarshalAs(UnmanagedType.LPStr)] string name, out uint id);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int PhysicalGpu(uint id, out IntPtr gpu);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Ansi)] internal delegate int GpuName(IntPtr gpu, StringBuilder name);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int GetTiming(uint id, ref NvTimingInput input, out NvTiming timing);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int GetScanout(uint id, ref NvScanout scanout);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int EnumCustom(uint id, uint index, ref NvCustomDisplay mode);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int Custom([In] uint[] ids, uint count, ref NvCustomDisplay mode);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int SaveCustom([In] uint[] ids, uint count, uint outputOnly, uint monitorOnly);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int RevertCustom([In] uint[] ids, uint count);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryEx(string file, IntPtr reserved, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)] static extern IntPtr GetProcAddress(IntPtr library, string name);
        [DllImport("kernel32.dll")] static extern bool FreeLibrary(IntPtr library);
        IntPtr library;
        Query query;
        Simple unload;
        bool initialized;
        readonly DisplayIdByName getDisplayId;
        readonly PhysicalGpu physicalGpu;
        readonly GpuName gpuName;
        readonly GetTiming getTiming;
        readonly EnumCustom enumCustom;
        readonly Custom tryCustom, deleteCustom;
        readonly SaveCustom saveCustom;
        readonly RevertCustom revertCustom;
        public Nvidia() : this(null) { }
        internal Nvidia(Query testQuery)
        {
            try {
                if (testQuery == null) {
                    string path = Path.Combine(Environment.SystemDirectory, "nvapi64.dll");
                    if (!File.Exists(path)) throw new InvalidOperationException("Driver de vídeo compatível não encontrado. Instale um driver correspondente à placa de vídeo deste computador.");
                    library = LoadLibraryEx(path, IntPtr.Zero, 0x800);
                    if (library == IntPtr.Zero) throw new InvalidOperationException("Não foi possível carregar a biblioteca do driver de vídeo (Windows " + Marshal.GetLastWin32Error() + ").");
                    IntPtr entry = GetProcAddress(library, "nvapi_QueryInterface");
                    if (entry == IntPtr.Zero) throw new InvalidOperationException("O driver não oferece a interface necessária para este recurso.");
                    query = (Query)Marshal.GetDelegateForFunctionPointer(entry, typeof(Query));
                } else query = testQuery;
                Check(Function<Simple>(0x0150e828)(), "iniciar o driver de vídeo");
                initialized = true;
                unload = Function<Simple>(0xd22bdd7e);
                getDisplayId = Function<DisplayIdByName>(0xae457190);
                physicalGpu = Function<PhysicalGpu>(0x9ea74659);
                gpuName = Function<GpuName>(0xceee8e9f);
                getTiming = Function<GetTiming>(0x175167e9);
                enumCustom = Function<EnumCustom>(0xa2072d59);
                tryCustom = Function<Custom>(0x1f7db630);
                deleteCustom = Function<Custom>(0x552e5b9b);
                saveCustom = Function<SaveCustom>(0x49882876);
                revertCustom = Function<RevertCustom>(0xcbbd40f0);
            } catch { Dispose(); throw; }
        }
        T Function<T>(uint id) where T : class
        {
            IntPtr pointer = query(id);
            if (pointer == IntPtr.Zero) throw new InvalidOperationException("O driver não oferece uma função necessária (código 0x" + id.ToString("X8") + "). Use um driver compatível com esta placa.");
            return (T)(object)Marshal.GetDelegateForFunctionPointer(pointer, typeof(T));
        }
        internal static uint Version<T>() { return (uint)Marshal.SizeOf(typeof(T)) | 0x10000u; }
        static void Check(int result, string action)
        {
            if (result == 0) return;
            string detail = result == -6 ? " Nenhuma placa de vídeo compatível está controlando este monitor." : result == -104 || result == -3 || result == -131 || result == -136 ? " O driver/monitor não oferece esse recurso nesta conexão." : result == -137 ? " Abra o programa como administrador." : result == -9 ? " O driver não aceitou o formato dos parâmetros solicitados." : "";
            throw new InvalidOperationException("Falha ao " + action + " (código do driver: " + result + ")." + detail);
        }
        public uint DisplayId(string device)
        {
            uint id; Check(getDisplayId(device, out id), "identificar o monitor"); return id;
        }
        internal NvScanout? ReadScanout(uint id)
        {
            var entry = query(0xe2e1e6f0); // NvAPI_GPU_GetScanoutConfigurationEx (optional).
            if (entry == IntPtr.Zero) return null;
            var read = (GetScanout)Marshal.GetDelegateForFunctionPointer(entry, typeof(GetScanout));
            var scan = new NvScanout { Version = Version<NvScanout>() };
            return read(id, ref scan) == 0 ? (NvScanout?)scan : null;
        }
        public NvidiaTarget Target(Display display)
        {
            uint id = DisplayId(display.Device);
            IntPtr gpu; Check(physicalGpu(id, out gpu), "identificar a placa de vídeo");
            var name = new StringBuilder(64); Check(gpuName(gpu, name), "ler o nome da GPU");
            var mode = NvCustomDisplay.Empty();
            int result = enumCustom(id, 0, ref mode);
            if (result != 0 && result != -7) Check(result, "verificar resoluções personalizadas");
            return new NvidiaTarget { DisplayId = id, GPU = name.ToString(), Supported = true };
        }
        public NvCustomDisplay Calculate(uint id, int width, int height, int hz)
        {
            if (width < 640 || height < 480 || width > 16384 || height > 16384 || width % 8 != 0 || hz < 24 || hz > 360)
                throw new InvalidOperationException("Dimensões ou frequência inválidas para a resolução solicitada.");
            var input = new NvTimingInput { Version = Version<NvTimingInput>(), Width = (uint)width, Height = (uint)height, Hz = hz, Type = 6 }; // NV_TIMING_OVERRIDE_CVT_RB
            NvTiming timing; Check(getTiming(id, ref input, out timing), "calcular os parâmetros da resolução");
            return BuildMode(width, height, timing);
        }
        internal static NvCustomDisplay BuildMode(int width, int height, NvTiming timing)
        {
            if (timing.HVisible != width || timing.VVisible != height || timing.HTotal <= width || timing.VTotal <= height || timing.PixelClock == 0 || timing.Interlaced != 0)
                throw new InvalidOperationException("O driver retornou parâmetros inválidos para o tamanho solicitado.");
            var mode = NvCustomDisplay.Empty();
            mode.Width = (uint)width; mode.Height = (uint)height; mode.Depth = 32; mode.ColorFormat = 21;
            mode.Partition = new NvViewport { Right = 1, Bottom = 1 };
            mode.XRatio = mode.YRatio = 1; mode.Timing = timing;
            if (mode.Timing.Extra.Name == null) mode.Timing.Extra.Name = new byte[40];
            return mode;
        }
        public NvCustomDisplay? FindCustom(uint id, int width, int height, int hz)
        {
            for (uint index = 0; index < 4096; index++) {
                var mode = NvCustomDisplay.Empty(); int result = enumCustom(id, index, ref mode);
                if (result == -7) return null;
                Check(result, "listar as resoluções personalizadas");
                double rate = mode.Timing.Extra.HzTimes1000 > 0 ? mode.Timing.Extra.HzTimes1000 / 1000.0 : mode.Timing.Extra.LogicalHz;
                if (mode.Width == width && mode.Height == height && Math.Abs(rate - hz) < .6 && (mode.Depth == 32 || mode.Depth == 0) && mode.Timing.Interlaced == 0) return mode;
            }
            throw new InvalidOperationException("A lista de resoluções excedeu o limite esperado.");
        }
        public void Try(uint id, NvCustomDisplay mode) { Check(tryCustom(new[] { id }, 1, ref mode), "testar a resolução"); }
        public void Save(uint id) { Check(saveCustom(new[] { id }, 1, 1, 1), "salvar a resolução para este monitor e saída"); }
        public void Revert(uint id) { Check(revertCustom(new[] { id }, 1), "encerrar o teste de resolução"); }
        public void Delete(uint id, NvCustomDisplay mode) { Check(deleteCustom(new[] { id }, 1, ref mode), "excluir a resolução criada"); }
        public void Dispose()
        {
            if (initialized && unload != null) { unload(); initialized = false; }
            if (library != IntPtr.Zero) { FreeLibrary(library); library = IntPtr.Zero; }
            GC.KeepAlive(query);
        }
    }
}
