using System.Reflection.Emit;
using WebAssembly.Runtime.Compilation;
namespace WebAssembly.Instructions;

/// <summary>
/// Provides shared functionality for SIMD instructions that read from linear memory.
/// </summary>
public abstract class SimdMemoryReadInstruction : SimdMemoryImmediateInstruction
{

    private protected SimdMemoryReadInstruction()
        : base()
    {
    }

    private protected SimdMemoryReadInstruction(Reader reader)
        : base(reader)
    {
    }

    private protected virtual System.Reflection.Emit.OpCode[] LoadOpCodes => [];

    /// <summary>
    /// Emits the code that turns what the load left on the stack (a pointer, or a scalar when <see cref="LoadOpCodes"/> is used) into the resulting vector.
    /// </summary>
    private protected virtual void EmitVectorCreation(CompilationContext context) =>
        context.Emit(OpCodes.Call, this.SimdOpCode.ToMethodInfo());

    internal sealed override void Compile(CompilationContext context)
    {
        ValidateAlignment();

        // The "unaligned." prefix is only valid immediately before an indirect load, so it cannot be left to the prolog:
        // a whole-vector load is a call (which reads unaligned memory anyway), and prefixing a call is an invalid program.
        MemoryImmediateInstruction.EmitMemoryAccessProlog(context, OpCode, MemoryIndex, Offset, Flags, Size, emitAlignment: false);

        var loadOpCodes = LoadOpCodes;
        if (loadOpCodes.Length != 0)
        {
            MemoryImmediateInstruction.EmitAlignment(context, Flags);
            foreach (var opCode in loadOpCodes)
            {
                context.Emit(opCode);
            }
        }

        EmitVectorCreation(context);

        context.Stack.Push(WebAssemblyValueType.Vector128);
    }
}
