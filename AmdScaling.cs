using System;
using System.Runtime.InteropServices;

namespace TelaUtil
{
    public sealed class ScalingState
    {
        public int GPUEnabled { get; set; }
        public int Expansion { get; set; }
    }
    public sealed partial class Amd
    {
        [StructLayout(LayoutKind.Sequential)]
        struct DisplayProperty { public int Size, Type, Expansion, Support, Current, Default; }
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_DFP_GPUScalingEnable_Get(IntPtr c, int adapter, int display, out int supported, out int current, out int def);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_DFP_GPUScalingEnable_Set(IntPtr c, int adapter, int display, int value);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_Display_Property_Get(IntPtr c, int adapter, int display, ref DisplayProperty property);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int ADL2_Display_Property_Set(IntPtr c, int adapter, int display, ref DisplayProperty property);
        public ScalingState GetScaling(AmdTarget target)
        {
            int support, current, def;
            Check(ADL2_DFP_GPUScalingEnable_Get(context, target.Adapter, target.Id.Logical, out support, out current, out def), "ler a escala da GPU");
            if (support == 0) throw new InvalidOperationException("Este monitor não oferece controle de escala pela GPU.");
            var p = new DisplayProperty { Size = Marshal.SizeOf(typeof(DisplayProperty)), Type = 1 };
            Check(ADL2_Display_Property_Get(context, target.Adapter, target.Id.Logical, ref p), "ler o modo de escala");
            if (p.Expansion < 0 || p.Expansion > 2) throw new InvalidOperationException("O driver retornou um modo de escala desconhecido.");
            return new ScalingState { GPUEnabled = current, Expansion = p.Expansion };
        }
        public void SetScaling(AmdTarget target, ScalingState state)
        {
            // Expansion mode is selected with iExpansionMode, not iCurrent.
            // Set it while GPU scaling is enabled, then restore the enable flag.
            Check(ADL2_DFP_GPUScalingEnable_Set(context, target.Adapter, target.Id.Logical, 1), "ativar a escala pela GPU");
            var p = new DisplayProperty { Size = Marshal.SizeOf(typeof(DisplayProperty)), Type = 1, Expansion = state.Expansion };
            Check(ADL2_Display_Property_Set(context, target.Adapter, target.Id.Logical, ref p), "selecionar o modo de escala");
            if (state.GPUEnabled == 0) Check(ADL2_DFP_GPUScalingEnable_Set(context, target.Adapter, target.Id.Logical, 0), "restaurar a escala pelo monitor");
            var actual = GetScaling(target);
            if (actual.GPUEnabled != state.GPUEnabled || actual.Expansion != state.Expansion) throw new InvalidOperationException("O driver não confirmou o modo de escala solicitado.");
            LastFlushStatus = ADL2_Flush_Driver_Data(context, target.Adapter);
        }
    }
}
