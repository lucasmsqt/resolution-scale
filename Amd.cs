using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace TelaUtil
{
    public sealed class AmdException : InvalidOperationException
    {
        public int Code { get; private set; }
        public AmdException(int code, string message) : base(message) { Code = code; }
    }
    // ABI declarations follow AMD's public ADL headers (GPUOpen display-library).
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    public struct AdapterInfo
    {
        public int Size, Index;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string UDID;
        public int Bus, Device, Function, Vendor;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string DisplayName;
        public int Present, Exist;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string DriverPath;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string DriverPathExt;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string PNP;
        public int OSIndex;
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct DisplayId { public int Logical, Physical, LogicalAdapter, PhysicalAdapter; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    public struct AdlDisplayInfo
    {
        public DisplayId Id;
        public int Controller;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Manufacturer;
        public int Type, Output, Connector, Mask, Value;
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct AdlMode
    {
        public int Adapter;
        public DisplayId Id;
        public int X, Y, Width, Height, Depth;
        public float Hz;
        public int Orientation, Flag, Mask, Value;
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct ModeRequest { public int Width, Height, ScanType, Hz, Standard; }
    [StructLayout(LayoutKind.Sequential)]
    public struct DetailedTiming
    {
        public int Size;
        public short Flags, HTotal, HDisplay, HSyncStart, HSyncWidth, VTotal, VDisplay, VSyncStart, VSyncWidth, PixelClock;
        public short OverscanRight, OverscanLeft, OverscanBottom, OverscanTop, Overscan8B, OverscanGR;
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct ModeInfo
    {
        public int Standard, Possible, Hz, Width, Height;
        public DetailedTiming Timing;
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct DetailedTimingX2
    {
        public int Size, Flags, HTotal, HDisplay, HSyncStart, HSyncWidth, VTotal, VDisplay, VSyncStart, VSyncWidth, PixelClock;
        public short OverscanRight, OverscanLeft, OverscanBottom, OverscanTop, Overscan8B, OverscanGR;
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct ModeInfoX2
    {
        public int Standard, Possible, Hz, Width, Height;
        public DetailedTimingX2 Timing;
    }
    public sealed class AmdTarget
    {
        public int Adapter { get; set; }
        public DisplayId Id { get; set; }
        public string GPU { get; set; }
        public string Monitor { get; set; }
        public bool Supported { get; set; }
    }
    public sealed partial class Amd : IDisposable
    {
        const string Dll = "atiadlxx.dll";
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr Alloc(int size);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_Main_Control_Create(Alloc alloc, int connected, out IntPtr context);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_Main_Control_Destroy(IntPtr context);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_Main_Control_Refresh(IntPtr context);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_Adapter_NumberOfAdapters_Get(IntPtr c, out int count);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_Adapter_AdapterInfo_Get(IntPtr c, IntPtr info, int bytes);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_Adapter_ModeTimingOverride_Caps(IntPtr c, int adapter, out int supported);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_Display_DisplayInfo_Get(IntPtr c, int adapter, out int count, out IntPtr list, int force);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_Display_Modes_Get(IntPtr c, int adapter, int display, out int count, out IntPtr list);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_Display_ModeTimingOverrideX2_Get(IntPtr c, int adapter, DisplayId id, ref ModeRequest request, out ModeInfo mode);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_Display_ModeTimingOverride_Set(IntPtr c, int adapter, int display, ref ModeInfo mode, int force);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_Display_ModeTimingOverrideX3_Get(IntPtr c, int adapter, DisplayId id, ref ModeRequest request, out ModeInfoX2 mode);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_Display_ModeTimingOverrideX2_Set(IntPtr c, int adapter, int display, ref ModeInfoX2 mode, int force);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_Display_ModeTimingOverride_Delete(IntPtr c, int adapter, DisplayId id, ref ModeRequest request, int force);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_Flush_Driver_Data(IntPtr c, int adapter);
        IntPtr context;
        readonly Alloc allocator = Marshal.AllocHGlobal;
        public int LastFlushStatus { get; private set; }
        public string LastRegistrationApi { get; private set; }
        public Amd() { Check(ADL2_Main_Control_Create(allocator, 1, out context), "iniciar o driver de vídeo"); }
        static void Check(int code, string action)
        {
            if (code < 0) throw new AmdException(code, "Falha ao " + action + " (código do driver: " + code + ")." + (code == -23 ? " Abra o programa como administrador." : code == -8 ? " Esse recurso não é aceito pelo driver/monitor." : ""));
        }
        public AmdTarget Target(Display screen)
        {
            Check(ADL2_Main_Control_Refresh(context), "atualizar os monitores");
            int count;
            Check(ADL2_Adapter_NumberOfAdapters_Get(context, out count), "ler as placas de vídeo");
            if (count < 1 || count > 128) throw new InvalidOperationException("Nenhuma placa de vídeo compatível disponível.");
            int size = Marshal.SizeOf(typeof(AdapterInfo));
            IntPtr buffer = Marshal.AllocHGlobal(size * count);
            try {
                for (int i = 0; i < count; i++) Marshal.StructureToPtr(new AdapterInfo { Size = size }, IntPtr.Add(buffer, i * size), false);
                Check(ADL2_Adapter_AdapterInfo_Get(context, buffer, count * size), "ler os dados da placa");
                for (int i = 0; i < count; i++) {
                    var a = (AdapterInfo)Marshal.PtrToStructure(IntPtr.Add(buffer, i * size), typeof(AdapterInfo));
                    if (a.Present == 0 || !string.Equals(a.DisplayName, screen.Device, StringComparison.OrdinalIgnoreCase)) continue;
                    int supported;
                    int capResult = ADL2_Adapter_ModeTimingOverride_Caps(context, a.Index, out supported);
                    int n; IntPtr displays;
                    Check(ADL2_Display_DisplayInfo_Get(context, a.Index, out n, out displays, 1), "ler os dados do monitor");
                    var candidates = new List<AdlDisplayInfo>();
                    try {
                        int ds = Marshal.SizeOf(typeof(AdlDisplayInfo));
                        for (int d = 0; d < n; d++) {
                            var display = (AdlDisplayInfo)Marshal.PtrToStructure(IntPtr.Add(displays, d * ds), typeof(AdlDisplayInfo));
                            if ((display.Value & 3) != 3) continue;
                            int nm; IntPtr modes;
                            if (ADL2_Display_Modes_Get(context, a.Index, display.Id.Logical, out nm, out modes) < 0) continue;
                            try {
                                for (int j = 0; j < nm; j++) {
                                    var m = (AdlMode)Marshal.PtrToStructure(IntPtr.Add(modes, j * Marshal.SizeOf(typeof(AdlMode))), typeof(AdlMode));
                                    if (m.X == screen.Mode.X && m.Y == screen.Mode.Y && m.Width == screen.Mode.Width && m.Height == screen.Mode.Height) { candidates.Add(display); break; }
                                }
                            } finally { if (modes != IntPtr.Zero) Marshal.FreeHGlobal(modes); }
                        }
                    } finally { if (displays != IntPtr.Zero) Marshal.FreeHGlobal(displays); }
                    if (candidates.Count != 1) throw new InvalidOperationException("Não foi possível identificar um único monitor. Use a opção Estender do Windows em vez de Duplicar.");
                    var selected = candidates[0];
                    return new AmdTarget { Adapter = a.Index, Id = selected.Id, GPU = a.Name, Monitor = selected.Name, Supported = capResult >= 0 && supported != 0 && (selected.Value & 0x80) != 0 };
                }
            } finally { Marshal.FreeHGlobal(buffer); }
            throw new InvalidOperationException("Este monitor não está conectado a uma placa de vídeo compatível com o recurso solicitado.");
        }
        public ModeInfo Calculate(AmdTarget target, int width, int height, int hz)
        {
            if (!target.Supported) throw new InvalidOperationException("O driver não permite resoluções personalizadas neste monitor.");
            var request = new ModeRequest { Width = width, Height = height, Hz = hz, Standard = 0x20 };
            ModeInfo info;
            Check(ADL2_Display_ModeTimingOverrideX2_Get(context, target.Adapter, target.Id, ref request, out info), "calcular o modo CVT-RB");
            if (info.Width != width || info.Height != height || info.Timing.HDisplay != width || info.Timing.VDisplay != height || info.Timing.HTotal <= width || info.Timing.VTotal <= height)
                throw new InvalidOperationException("O driver não retornou um timing válido para este tamanho. Use uma largura múltipla de 8.");
            return info;
        }
        public void Register(AmdTarget target, ModeInfo info)
        {
            bool legacy = false;
            try {
                var extended = CalculateExtended(target, info.Width, info.Height, info.Hz);
                int result = ADL2_Display_ModeTimingOverrideX2_Set(context, target.Adapter, target.Id.Logical, ref extended, 1);
                if (result == -8) legacy = true;
                else {
                    CheckRegistration(result, info);
                    LastRegistrationApi = "ADL2_Display_ModeTimingOverrideX2_Set";
                }
            } catch (EntryPointNotFoundException) { legacy = true; }
            catch (AmdException ex) { if (ex.Code != -8) throw; legacy = true; }
            if (legacy) {
                // The old ADL implementation on consumer drivers can reject clocks
                // above signed 16-bit range. Never wrap one through the legacy API.
                if (info.Timing.PixelClock < 0) throw new InvalidOperationException("Este driver não oferece o recurso necessário para cadastrar " + info.Width + " × " + info.Height + " a " + info.Hz + " Hz. Use Testar à esquerda para manter a frequência física atual, ou cadastre explicitamente em 60 Hz.");
                CheckRegistration(ADL2_Display_ModeTimingOverride_Set(context, target.Adapter, target.Id.Logical, ref info, 1), info);
                LastRegistrationApi = "ADL2_Display_ModeTimingOverride_Set";
            }
            // Some consumer drivers return ADL_ERR here even after a successful
            // registration. Verify OS enumeration separately and report persistence.
            LastFlushStatus = ADL2_Flush_Driver_Data(context, target.Adapter);
        }
        public ModeInfoX2 CalculateExtended(AmdTarget target, int width, int height, int hz)
        {
            if (!target.Supported) throw new InvalidOperationException("O driver não permite resoluções personalizadas neste monitor.");
            var request = new ModeRequest { Width = width, Height = height, Hz = hz, Standard = 0x20 };
            ModeInfoX2 info;
            Check(ADL2_Display_ModeTimingOverrideX3_Get(context, target.Adapter, target.Id, ref request, out info), "calcular os parâmetros da resolução");
            if (info.Width != width || info.Height != height || info.Hz != hz || info.Timing.HDisplay != width || info.Timing.VDisplay != height || info.Timing.HTotal <= width || info.Timing.VTotal <= height || info.Timing.PixelClock <= 0)
                throw new InvalidOperationException("O driver não retornou parâmetros válidos para este tamanho e frequência.");
            return info;
        }
        static void CheckRegistration(int result, ModeInfo info)
        {
            if (result == -1) throw new InvalidOperationException("O driver recusou " + info.Width + " × " + info.Height + " a " + info.Hz + " Hz (código do driver: -1). Você pode tentar Testar à esquerda, que mantém o sinal físico atual, ou escolher 60 Hz para um cadastro convencional. A frequência não foi reduzida automaticamente.");
            Check(result, "cadastrar " + info.Width + " × " + info.Height + " a " + info.Hz + " Hz no driver");
        }
        public void Delete(AmdTarget target, int width, int height, int hz)
        {
            var request = new ModeRequest { Width = width, Height = height, Hz = hz, Standard = 0x20 };
            Check(ADL2_Display_ModeTimingOverride_Delete(context, target.Adapter, target.Id, ref request, 1), "remover a resolução criada");
            LastFlushStatus = ADL2_Flush_Driver_Data(context, target.Adapter);
        }
        public void Dispose() { if (context != IntPtr.Zero) { ADL2_Main_Control_Destroy(context); context = IntPtr.Zero; } GC.KeepAlive(allocator); }
    }
}
