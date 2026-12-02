using System;
using System.Reflection.Emit;
using WebAssembly.Runtime;
using WebAssembly.Runtime.Compilation;

namespace WebAssembly.Instructions;

/// <summary>
/// Copy a range of an element segment into a table.  The operands are the table index to copy to, the offset within the segment to copy from and the length of the range.
/// A segment has nothing to copy once <see cref="ElementDrop"/> discarded it, nor if it is not passive (<see cref="Element.Mode"/>).
/// </summary>
public class TableInit : BulkMemoryInstruction
{
    /// <summary>
    /// Always <see cref="MiscellaneousOpCode.TableInit"/>.
    /// </summary>
    public sealed override MiscellaneousOpCode MiscellaneousOpCode => MiscellaneousOpCode.TableInit;

    /// <summary>
    /// The index of the element segment to copy from.
    /// </summary>
    public uint ElementIndex { get; set; }

    /// <summary>
    /// The index of the table to copy to, 0 unless the module has more than one.
    /// </summary>
    public uint TableIndex { get; set; }

    /// <summary>
    /// Creates a new <see cref="TableInit"/> instance.
    /// </summary>
    public TableInit()
    {
    }

    internal TableInit(Reader reader)
    {
        ElementIndex = reader.ReadVarUInt32();
        TableIndex = reader.ReadVarUInt32();
    }

    internal sealed override void WriteTo(Writer writer)
    {
        base.WriteTo(writer);
        writer.WriteVar(this.ElementIndex);
        writer.WriteVar(this.TableIndex);
    }

    /// <summary>
    /// Determines whether this instruction is identical to another.
    /// </summary>
    /// <param name="other">The instruction to compare against.</param>
    /// <returns>True if they have the same type and value, otherwise false.</returns>
    public override bool Equals(Instruction? other) =>
        other is TableInit instruction
        && instruction.ElementIndex == this.ElementIndex
        && instruction.TableIndex == this.TableIndex
        ;

    /// <summary>
    /// Returns a simple hash code based on the value of the instruction.
    /// </summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), (int)this.ElementIndex, (int)this.TableIndex);

    internal sealed override void Compile(CompilationContext context)
    {
        this.PopOperands(context);

        var segment = context.GetElementSegment(this.ElementIndex);

        context.EmitLoadTable(this.TableIndex);
        if (segment == null)
        {
            //Only a passive segment has anything to copy; the others count as discarded from the start.
            context.Emit(OpCodes.Ldnull);
        }
        else
        {
            context.EmitLoadThis();
            context.Emit(OpCodes.Ldfld, segment);
        }

        context.Emit(OpCodes.Call, context[HelperMethod.TableInit, static (helper, c) =>
        {
            var builder = c.CheckedExportsBuilder.DefineMethod(
                $"☣ {helper}",
                CompilationContext.HelperMethodAttributes,
                typeof(void),
                [
                    typeof(uint), //Index within the table
                    typeof(uint), //Offset within the segment
                    typeof(uint), //Length
                    typeof(FunctionTable),
                    typeof(Delegate[]), //Segment, null once it was discarded
                ]
                );

            var il = builder.GetILGenerator();
            il.Emit(OpCodes.Ldarg_3);
            il.EmitLoadArg(4);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Call, typeof(FunctionTable).GetMethod(nameof(FunctionTable.CopyFrom), [typeof(Delegate[]), typeof(uint), typeof(uint), typeof(uint)])!);
            il.Emit(OpCodes.Ret);

            return builder;
        }
        ]);
    }
}
