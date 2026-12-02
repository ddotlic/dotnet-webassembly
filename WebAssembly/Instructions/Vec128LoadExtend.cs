using System.Reflection.Emit;
using WebAssembly.Runtime.Compilation;
using static WebAssembly.SimdOpCodeExtensions;

namespace WebAssembly.Instructions;

/// <summary>
/// Common features of SIMD instructions that load half a vector from memory and extend each lane to twice its width.
/// </summary>
public abstract class Vec128LoadExtend : SimdMemoryReadInstruction
{
    private protected Vec128LoadExtend()
    {
    }

    private protected Vec128LoadExtend(Reader reader)
        : base(reader)
    {
    }

    // Every variant reads 64 bits: 8x8, 16x4 and 32x2 only differ in how those bits are split into lanes.
    private protected override byte Size => 8;

    private protected override System.Reflection.Emit.OpCode[] LoadOpCodes => [OpCodes.Ldind_I8];

    private protected override void EmitVectorCreation(CompilationContext context)
    {
        // Stack: [i64] -> the loaded bits become the lower half of a vector (the upper half is zero)...
        context.Emit(OpCodes.Call, FindVector128Method("CreateScalar", typeof(ulong), 1, false));

        // ...and widening the lower half, as signed or unsigned lanes of the source width, produces the result.
        context.Emit(OpCodes.Call, this.SimdOpCode.ToMethodInfo());
    }
}
