using System;
using System.Reflection.Emit;
using WebAssembly.Runtime.Compilation;

namespace WebAssembly.Instructions;

/// <summary>
/// Discard an element segment, after which <see cref="TableInit"/> finds nothing in it to copy.
/// </summary>
public class ElementDrop : MiscellaneousInstruction
{
    /// <summary>
    /// Always <see cref="MiscellaneousOpCode.ElementDrop"/>.
    /// </summary>
    public sealed override MiscellaneousOpCode MiscellaneousOpCode => MiscellaneousOpCode.ElementDrop;

    /// <summary>
    /// The index of the element segment to discard.
    /// </summary>
    public uint ElementIndex { get; set; }

    /// <summary>
    /// Creates a new <see cref="ElementDrop"/> instance.
    /// </summary>
    public ElementDrop()
    {
    }

    internal ElementDrop(Reader reader)
    {
        ElementIndex = reader.ReadVarUInt32();
    }

    internal sealed override void WriteTo(Writer writer)
    {
        base.WriteTo(writer);
        writer.WriteVar(this.ElementIndex);
    }

    /// <summary>
    /// Determines whether this instruction is identical to another.
    /// </summary>
    /// <param name="other">The instruction to compare against.</param>
    /// <returns>True if they have the same type and value, otherwise false.</returns>
    public override bool Equals(Instruction? other) =>
        other is ElementDrop instruction
        && instruction.ElementIndex == this.ElementIndex
        ;

    /// <summary>
    /// Returns a simple hash code based on the value of the instruction.
    /// </summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), (int)this.ElementIndex);

    internal sealed override void Compile(CompilationContext context)
    {
        //A segment that is not passive counts as discarded from the start, so there is nothing to do for it.
        if (context.GetElementSegment(this.ElementIndex) is not { } segment)
            return;

        //A discarded segment is one whose field is null, which also lets the garbage collector have its entries.
        context.EmitLoadThis();
        context.Emit(OpCodes.Ldnull);
        context.Emit(OpCodes.Stfld, segment);
    }
}
