using System.Reflection.Emit;
using WebAssembly.Runtime;
using WebAssembly.Runtime.Compilation;

namespace WebAssembly.Instructions;

/// <summary>
/// Set every byte in a range of linear memory to a value.  The operands are the address of the range, the value (of which the low 8 bits are used) and the length of the range.
/// </summary>
public class MemoryFill : BulkMemoryInstruction
{
    /// <summary>
    /// Always <see cref="MiscellaneousOpCode.MemoryFill"/>.
    /// </summary>
    public sealed override MiscellaneousOpCode MiscellaneousOpCode => MiscellaneousOpCode.MemoryFill;

    /// <summary>
    /// The index of the linear memory to fill, 0 unless the module has more than one.
    /// </summary>
    public uint MemoryIndex { get; set; }

    /// <summary>
    /// Creates a new  <see cref="MemoryFill"/> instance.
    /// </summary>
    public MemoryFill()
    {
    }

    internal MemoryFill(Reader reader)
    {
        MemoryIndex = reader.ReadVarUInt32();
    }

    internal sealed override void WriteTo(Writer writer)
    {
        base.WriteTo(writer);
        writer.WriteVar(this.MemoryIndex);
    }

    /// <summary>
    /// Determines whether this instruction is identical to another.
    /// </summary>
    /// <param name="other">The instruction to compare against.</param>
    /// <returns>True if they have the same type and value, otherwise false.</returns>
    public override bool Equals(Instruction? other) =>
        other is MemoryFill instruction
        && instruction.MemoryIndex == this.MemoryIndex
        ;

    /// <summary>
    /// Returns a simple hash code based on the value of the instruction.
    /// </summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), (int)this.MemoryIndex);

    internal sealed override void Compile(CompilationContext context)
    {
        this.PopOperands(context);

        context.EmitLoadMemory(this.MemoryIndex);
        context.Emit(OpCodes.Call, context[HelperMethod.MemoryFill, static (helper, c) =>
        {
            var builder = c.CheckedExportsBuilder.DefineMethod(
                $"☣ {helper}",
                CompilationContext.HelperMethodAttributes,
                typeof(void),
                [
                    typeof(uint), //Address
                    typeof(int), //Value
                    typeof(uint), //Length
                    typeof(UnmanagedMemory),
                ]
                );

            var il = builder.GetILGenerator();
            var done = il.DefineLabel();

            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Ldarg_3);
            il.Emit(OpCodes.Call, UnmanagedMemory.SizeGetter);
            EmitRangeCheck(il, c);

            //Nothing to write, and a memory without pages has no address to hand over.
            il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Brfalse_S, done);

            EmitNativeAddress(il, 3, 0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Conv_U1);
            il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Unaligned, (byte)1);
            il.Emit(OpCodes.Initblk);

            il.MarkLabel(done);
            il.Emit(OpCodes.Ret);

            return builder;
        }
        ]);
    }
}
