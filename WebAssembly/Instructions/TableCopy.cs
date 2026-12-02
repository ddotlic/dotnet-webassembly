using System;
using System.Reflection.Emit;
using WebAssembly.Runtime;
using WebAssembly.Runtime.Compilation;

namespace WebAssembly.Instructions;

/// <summary>
/// Copy a range of a table to another place, in the same table or another one.  The operands are the index to copy to, the index to copy from and the length of the range.
/// The ranges may overlap.
/// </summary>
public class TableCopy : BulkMemoryInstruction
{
    /// <summary>
    /// Always <see cref="MiscellaneousOpCode.TableCopy"/>.
    /// </summary>
    public sealed override MiscellaneousOpCode MiscellaneousOpCode => MiscellaneousOpCode.TableCopy;

    /// <summary>
    /// The index of the table to copy to, 0 unless the module has more than one.
    /// </summary>
    public uint DestinationTableIndex { get; set; }

    /// <summary>
    /// The index of the table to copy from, 0 unless the module has more than one.
    /// </summary>
    public uint SourceTableIndex { get; set; }

    /// <summary>
    /// Creates a new <see cref="TableCopy"/> instance.
    /// </summary>
    public TableCopy()
    {
    }

    internal TableCopy(Reader reader)
    {
        DestinationTableIndex = reader.ReadVarUInt32();
        SourceTableIndex = reader.ReadVarUInt32();
    }

    internal sealed override void WriteTo(Writer writer)
    {
        base.WriteTo(writer);
        writer.WriteVar(this.DestinationTableIndex);
        writer.WriteVar(this.SourceTableIndex);
    }

    /// <summary>
    /// Determines whether this instruction is identical to another.
    /// </summary>
    /// <param name="other">The instruction to compare against.</param>
    /// <returns>True if they have the same type and value, otherwise false.</returns>
    public override bool Equals(Instruction? other) =>
        other is TableCopy instruction
        && instruction.DestinationTableIndex == this.DestinationTableIndex
        && instruction.SourceTableIndex == this.SourceTableIndex
        ;

    /// <summary>
    /// Returns a simple hash code based on the value of the instruction.
    /// </summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), (int)this.DestinationTableIndex, (int)this.SourceTableIndex);

    internal sealed override void Compile(CompilationContext context)
    {
        this.PopOperands(context);

        context.EmitLoadTable(this.DestinationTableIndex);
        context.EmitLoadTable(this.SourceTableIndex);
        context.Emit(OpCodes.Call, context[HelperMethod.TableCopy, static (helper, c) =>
        {
            var builder = c.CheckedExportsBuilder.DefineMethod(
                $"☣ {helper}",
                CompilationContext.HelperMethodAttributes,
                typeof(void),
                [
                    typeof(uint), //Index to copy to
                    typeof(uint), //Index to copy from
                    typeof(uint), //Length
                    typeof(FunctionTable), //Destination
                    typeof(FunctionTable), //Source
                ]
                );

            var il = builder.GetILGenerator();
            il.Emit(OpCodes.Ldarg_3);
            il.EmitLoadArg(4);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Call, typeof(FunctionTable).GetMethod(nameof(FunctionTable.CopyFrom), [typeof(FunctionTable), typeof(uint), typeof(uint), typeof(uint)])!);
            il.Emit(OpCodes.Ret);

            return builder;
        }
        ]);
    }
}
