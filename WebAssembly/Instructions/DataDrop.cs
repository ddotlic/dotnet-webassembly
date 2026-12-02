using System.Reflection.Emit;
using WebAssembly.Runtime.Compilation;

namespace WebAssembly.Instructions;

/// <summary>
/// Discard the contents of a data segment.  It can be dropped again, and <see cref="MemoryInit"/> can still use it with a length of zero.
/// </summary>
public class DataDrop : MiscellaneousInstruction
{
    /// <summary>
    /// Always <see cref="MiscellaneousOpCode.DataDrop"/>.
    /// </summary>
    public sealed override MiscellaneousOpCode MiscellaneousOpCode => MiscellaneousOpCode.DataDrop;

    /// <summary>
    /// The index of the data segment to discard.  The module needs a data count section (<see cref="Module.DataCount"/>) for it.
    /// </summary>
    public uint DataIndex { get; set; }

    /// <summary>
    /// Creates a new  <see cref="DataDrop"/> instance.
    /// </summary>
    public DataDrop()
    {
    }

    internal DataDrop(Reader reader)
    {
        DataIndex = reader.ReadVarUInt32();
    }

    internal sealed override void WriteTo(Writer writer)
    {
        base.WriteTo(writer);
        writer.WriteVar(this.DataIndex);
    }

    /// <summary>
    /// Determines whether this instruction is identical to another.
    /// </summary>
    /// <param name="other">The instruction to compare against.</param>
    /// <returns>True if they have the same type and value, otherwise false.</returns>
    public override bool Equals(Instruction? other) =>
        other is DataDrop instruction
        && instruction.DataIndex == this.DataIndex
        ;

    /// <summary>
    /// Returns a simple hash code based on the value of the instruction.
    /// </summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), (int)this.DataIndex);

    internal sealed override void Compile(CompilationContext context)
    {
        var segment = context.GetDataSegment(this.DataIndex);

        //A segment without bytes is one whose field is null, which also lets the garbage collector have them.
        context.EmitLoadThis();
        context.Emit(OpCodes.Ldnull);
        context.Emit(OpCodes.Stfld, segment);
    }
}
