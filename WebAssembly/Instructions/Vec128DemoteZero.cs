using System.Reflection.Emit;
using WebAssembly.Runtime.Compilation;
using static WebAssembly.SimdOpCodeExtensions;

namespace WebAssembly.Instructions;

/// <summary>
/// Implements f32x4.demote_f64x2_zero: the two 64-bit floats become the two low 32-bit lanes, the two high lanes are zero.
/// </summary>
public abstract class Vec128DemoteZero : SimdInstruction
{
    private protected Vec128DemoteZero() { }

    internal sealed override void Compile(CompilationContext context)
    {
        context.PopStackNoReturn(OpCode, WebAssemblyValueType.Vector128);
        context.Stack.Push(WebAssemblyValueType.Vector128);

        // Narrow(lower, upper) converts both operands and concatenates them, so a zero "upper" yields the zeroed high lanes.
        // Stack: [f64x2] -> [f64x2, zero] -> [f32x4]
        context.Emit(OpCodes.Call, FindVector128Getter("Zero", typeof(double)));
        context.Emit(OpCodes.Call, FindVector128Method("Narrow", typeof(double), 2, false));
    }
}
