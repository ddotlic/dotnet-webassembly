using System;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using WebAssembly.Runtime;
using WebAssembly.Runtime.Compilation;

namespace WebAssembly.Instructions;

/// <summary>
/// Copy a range of a data segment into linear memory.  The operands are the address to copy to, the offset within the segment to copy from and the length of the range.
/// A segment has no bytes to copy once <see cref="DataDrop"/> discarded it, nor if it is not passive (<see cref="Data.IsPassive"/>).
/// </summary>
public class MemoryInit : BulkMemoryInstruction
{
    /// <summary>
    /// Always <see cref="MiscellaneousOpCode.MemoryInit"/>.
    /// </summary>
    public sealed override MiscellaneousOpCode MiscellaneousOpCode => MiscellaneousOpCode.MemoryInit;

    /// <summary>
    /// The index of the data segment to copy from.  The module needs a data count section (<see cref="Module.DataCount"/>) for it.
    /// </summary>
    public uint DataIndex { get; set; }

    /// <summary>
    /// The index of the linear memory to copy to, 0 unless the module has more than one.
    /// </summary>
    public uint MemoryIndex { get; set; }

    /// <summary>
    /// Creates a new  <see cref="MemoryInit"/> instance.
    /// </summary>
    public MemoryInit()
    {
    }

    internal MemoryInit(Reader reader)
    {
        DataIndex = reader.ReadVarUInt32();
        MemoryIndex = reader.ReadVarUInt32();
    }

    internal sealed override void WriteTo(Writer writer)
    {
        base.WriteTo(writer);
        writer.WriteVar(this.DataIndex);
        writer.WriteVar(this.MemoryIndex);
    }

    /// <summary>
    /// Determines whether this instruction is identical to another.
    /// </summary>
    /// <param name="other">The instruction to compare against.</param>
    /// <returns>True if they have the same type and value, otherwise false.</returns>
    public override bool Equals(Instruction? other) =>
        other is MemoryInit instruction
        && instruction.DataIndex == this.DataIndex
        && instruction.MemoryIndex == this.MemoryIndex
        ;

    /// <summary>
    /// Returns a simple hash code based on the value of the instruction.
    /// </summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), (int)this.DataIndex, (int)this.MemoryIndex);

    internal sealed override void Compile(CompilationContext context)
    {
        this.PopOperands(context);

        var segment = context.GetDataSegment(this.DataIndex);

        context.EmitLoadMemory(this.MemoryIndex);
        context.EmitLoadThis();
        context.Emit(OpCodes.Ldfld, segment);
        context.Emit(OpCodes.Call, context[HelperMethod.MemoryInit, static (helper, c) =>
        {
            var builder = c.CheckedExportsBuilder.DefineMethod(
                $"☣ {helper}",
                CompilationContext.HelperMethodAttributes,
                typeof(void),
                [
                    typeof(uint), //Address
                    typeof(uint), //Offset within the segment
                    typeof(uint), //Length
                    typeof(UnmanagedMemory),
                    typeof(byte[]), //Segment, null when it has no bytes
                ]
                );

            var il = builder.GetILGenerator();
            var hasBytes = il.DefineLabel();
            var hasSize = il.DefineLabel();
            var done = il.DefineLabel();

            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Ldarg_3);
            il.Emit(OpCodes.Call, UnmanagedMemory.SizeGetter);
            EmitRangeCheck(il, c);

            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldarg_2);
            il.EmitLoadArg(4);
            il.Emit(OpCodes.Brtrue_S, hasBytes);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Br_S, hasSize);
            il.MarkLabel(hasBytes);
            il.EmitLoadArg(4);
            il.Emit(OpCodes.Ldlen);
            il.Emit(OpCodes.Conv_U4);
            il.MarkLabel(hasSize);
            EmitRangeCheck(il, c);

            //Nothing to copy, which is the only length that gets here without a segment.
            il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Brfalse_S, done);

            il.EmitLoadArg(4);
            il.Emit(OpCodes.Ldarg_1);
            EmitNativeAddress(il, 3, 0);
            il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Call, typeof(Marshal).GetMethod(nameof(Marshal.Copy), [typeof(byte[]), typeof(int), typeof(IntPtr), typeof(int)])!);

            il.MarkLabel(done);
            il.Emit(OpCodes.Ret);

            return builder;
        }
        ]);
    }
}
