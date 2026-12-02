using System;
using System.Reflection.Emit;
using WebAssembly.Runtime;
using WebAssembly.Runtime.Compilation;

namespace WebAssembly.Instructions;

/// <summary>
/// Copy a range of linear memory to another range, which may overlap it or be in another linear memory.  The operands are the address to copy to, the address to copy from and the length of the range.
/// </summary>
public class MemoryCopy : BulkMemoryInstruction
{
    /// <summary>
    /// Always <see cref="MiscellaneousOpCode.MemoryCopy"/>.
    /// </summary>
    public sealed override MiscellaneousOpCode MiscellaneousOpCode => MiscellaneousOpCode.MemoryCopy;

    /// <summary>
    /// The index of the linear memory to copy to, 0 unless the module has more than one.
    /// </summary>
    public uint DestinationMemoryIndex { get; set; }

    /// <summary>
    /// The index of the linear memory to copy from, 0 unless the module has more than one.
    /// </summary>
    public uint SourceMemoryIndex { get; set; }

    /// <summary>
    /// Creates a new  <see cref="MemoryCopy"/> instance.
    /// </summary>
    public MemoryCopy()
    {
    }

    internal MemoryCopy(Reader reader)
    {
        DestinationMemoryIndex = reader.ReadVarUInt32();
        SourceMemoryIndex = reader.ReadVarUInt32();
    }

    internal sealed override void WriteTo(Writer writer)
    {
        base.WriteTo(writer);
        writer.WriteVar(this.DestinationMemoryIndex);
        writer.WriteVar(this.SourceMemoryIndex);
    }

    /// <summary>
    /// Determines whether this instruction is identical to another.
    /// </summary>
    /// <param name="other">The instruction to compare against.</param>
    /// <returns>True if they have the same type and value, otherwise false.</returns>
    public override bool Equals(Instruction? other) =>
        other is MemoryCopy instruction
        && instruction.DestinationMemoryIndex == this.DestinationMemoryIndex
        && instruction.SourceMemoryIndex == this.SourceMemoryIndex
        ;

    /// <summary>
    /// Returns a simple hash code based on the value of the instruction.
    /// </summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), (int)this.DestinationMemoryIndex, (int)this.SourceMemoryIndex);

    internal sealed override void Compile(CompilationContext context)
    {
        this.PopOperands(context);

        context.EmitLoadMemory(this.DestinationMemoryIndex);
        context.EmitLoadMemory(this.SourceMemoryIndex);
        context.Emit(OpCodes.Call, context[HelperMethod.MemoryCopy, static (helper, c) =>
        {
            var builder = c.CheckedExportsBuilder.DefineMethod(
                $"☣ {helper}",
                CompilationContext.HelperMethodAttributes,
                typeof(void),
                [
                    typeof(uint), //Destination address
                    typeof(uint), //Source address
                    typeof(uint), //Length
                    typeof(UnmanagedMemory), //Destination
                    typeof(UnmanagedMemory), //Source
                ]
                );

            var il = builder.GetILGenerator();
            var done = il.DefineLabel();

            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Ldarg_3);
            il.Emit(OpCodes.Call, UnmanagedMemory.SizeGetter);
            EmitRangeCheck(il, c);

            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldarg_2);
            il.EmitLoadArg(4);
            il.Emit(OpCodes.Call, UnmanagedMemory.SizeGetter);
            EmitRangeCheck(il, c);

            //Nothing to copy, and a memory without pages has no address to hand over.
            il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Brfalse_S, done);

            //The ranges can overlap, which rules out the cpblk instruction: unlike it, this method copies as if through a buffer.
            EmitNativeAddress(il, 4, 1);
            EmitNativeAddress(il, 3, 0);
            il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Conv_U8);
            il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Conv_U8);
            var pointer = typeof(void).MakePointerType();
            il.Emit(OpCodes.Call, typeof(Buffer).GetMethod(nameof(Buffer.MemoryCopy), [pointer, pointer, typeof(long), typeof(long)])!);

            il.MarkLabel(done);
            il.Emit(OpCodes.Ret);

            return builder;
        }
        ]);
    }
}
