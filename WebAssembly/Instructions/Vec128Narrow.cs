using System;
using System.Reflection.Emit;
using System.Runtime.Intrinsics;
using WebAssembly.Runtime.Compilation;
using static WebAssembly.SimdOpCodeExtensions;

namespace WebAssembly.Instructions;

/// <summary>
/// Implements the narrowing instructions, which combine the lanes of two vectors into one vector of half-width lanes.
/// The source lanes are always signed; the suffix selects whether they saturate to the signed or unsigned destination range.
/// </summary>
public abstract class Vec128Narrow : SimdInstruction
{
    private protected Vec128Narrow() { }

    internal sealed override void Compile(CompilationContext context)
    {
        context.PopStackNoReturn(OpCode, WebAssemblyValueType.Vector128, WebAssemblyValueType.Vector128);
        context.Stack.Push(WebAssemblyValueType.Vector128);

        var (signedSource, unsignedSource, toSigned) = SimdOpCode switch
        {
            SimdOpCode.Int8X16NarrowI16X8Signed => (typeof(short), typeof(ushort), true),
            SimdOpCode.Int8X16NarrowI16X8Unsigned => (typeof(short), typeof(ushort), false),
            SimdOpCode.Int16X8NarrowI32X4Signed => (typeof(int), typeof(uint), true),
            SimdOpCode.Int16X8NarrowI32X4Unsigned => (typeof(int), typeof(uint), false),
            _ => throw new InvalidOperationException($"Unsupported opcode '{SimdOpCode.ToNativeName()}' for narrow."),
        };

        // Stack: [low, high]
        if (toSigned)
        {
            // Signed source to signed destination is exactly what the signed overload does.
            context.Emit(OpCodes.Call, FindVector128Method("NarrowWithSaturation", signedSource, 2, false));
            return;
        }

        // Signed source to unsigned destination has no direct equivalent: the unsigned overload would read a negative
        // lane as a huge positive one and saturate it to the maximum instead of to zero.  Clamping the negatives to
        // zero first makes both views agree, after which the unsigned overload applies the upper bound.
        var zero = FindVector128Getter("Zero", signedSource);
        var max = FindVector128Method("Max", signedSource, 2, true);

        var high = context.DeclareLocal(typeof(Vector128<>).MakeGenericType(signedSource));
        context.Emit(OpCodes.Stloc, high.LocalIndex);

        // Stack: [low] -> [Max(low, 0)]
        context.Emit(OpCodes.Call, zero);
        context.Emit(OpCodes.Call, max);

        // Stack: [Max(low, 0)] -> [Max(low, 0), Max(high, 0)]
        context.Emit(OpCodes.Ldloc, high.LocalIndex);
        context.Emit(OpCodes.Call, zero);
        context.Emit(OpCodes.Call, max);

        context.Emit(OpCodes.Call, FindVector128Method("NarrowWithSaturation", unsignedSource, 2, false));
    }
}
