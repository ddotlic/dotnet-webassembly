using System.Reflection.Emit;
using WebAssembly.Runtime.Compilation;
using static WebAssembly.SimdOpCodeExtensions;

namespace WebAssembly.Instructions;

/// <summary>
/// Implements f64x2.convert_low_i32x4_s and f64x2.convert_low_i32x4_u: the two low 32-bit integer lanes become 64-bit floats.
/// </summary>
public abstract class Vec128ConvertLow : SimdInstruction
{
    private protected Vec128ConvertLow() { }

    internal sealed override void Compile(CompilationContext context)
    {
        context.PopStackNoReturn(OpCode, WebAssemblyValueType.Vector128);
        context.Stack.Push(WebAssemblyValueType.Vector128);

        var (source, widened) = SimdOpCode == SimdOpCode.Float64X2ConvertLowI32X4Signed
            ? (typeof(int), typeof(long))
            : (typeof(uint), typeof(ulong));

        // There is no direct 32-bit integer to 64-bit float vector conversion, so widen the low lanes to 64-bit integers
        // (sign- or zero-extending as appropriate) and convert those; every 32-bit value is exactly representable.
        // Stack: [i32x4] -> [i64x2] -> [f64x2]
        context.Emit(OpCodes.Call, FindVector128Method("WidenLower", source, 1, true));
        context.Emit(OpCodes.Call, FindVector128Method("ConvertToDouble", widened, 1, true));
    }
}
