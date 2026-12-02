using System;
using System.Numerics;
using WebAssembly.Runtime;
using static WebAssembly.Instructions.MemoryImmediateInstruction;

namespace WebAssembly.Instructions;

/// <summary>
/// Common features of SIMD instructions that access linear memory.
/// </summary>
public abstract class SimdMemoryImmediateInstruction : SimdInstruction, IEquatable<SimdMemoryImmediateInstruction>
{
    /// <summary>
    /// A bitfield which currently contains the alignment in the least significant bits, encoded as log2(alignment).
    /// </summary>
    public Options Flags { get; set; }

    /// <summary>
    /// The index within linear memory for the access operation.
    /// </summary>
    public uint Offset { get; set; }

    private protected SimdMemoryImmediateInstruction()
    {
    }

    private protected SimdMemoryImmediateInstruction(Reader reader)
    {
        Flags = ReadFlags(reader);
        Offset = reader.ReadVarUInt32();
    }

    /// <summary>
    /// Reads the alignment immediate that every SIMD memory instruction starts with.
    /// </summary>
    /// <exception cref="ModuleLoadException">The instruction addresses a memory other than the first one.</exception>
    internal static Options ReadFlags(Reader reader)
    {
        var offset = reader.Offset;
        var flags = (Options)reader.ReadVarUInt32();

        // Bit 6 announces that a memory index follows (the multi-memory proposal).  Carrying on as if it were absent
        // would shift every remaining immediate by one byte and misread the rest of the function.
        if (((uint)flags & 0x40) != 0)
            throw new ModuleLoadException("Memory instructions with a memory index (multiple memories) are not supported.", offset);

        return flags;
    }

    internal sealed override void WriteTo(Writer writer)
    {
        base.WriteTo(writer);
        writer.WriteVar((uint)this.Flags);
        writer.WriteVar(this.Offset);
    }

    private protected abstract byte Size { get; }

    /// <summary>
    /// Rejects an alignment hint that is larger than the number of bytes the instruction accesses, as the specification requires.
    /// </summary>
    /// <exception cref="CompilerException">The alignment exceeds the natural alignment of the access.</exception>
    private protected void ValidateAlignment()
    {
        // Flags carries log2(alignment), and the natural alignment of an access is its width in bytes.
        if ((uint)Flags > (uint)BitOperations.Log2(Size))
            throw new CompilerException($"Alignment of {SimdOpCode.ToNativeName()} must not be larger than natural ({Size} bytes).");
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj) => this.Equals(obj as SimdMemoryImmediateInstruction);

    /// <summary>
    /// Determines whether this instruction is identical to another.
    /// </summary>
    /// <param name="other">The instruction to compare against.</param>
    /// <returns>True if they have the same type and value, otherwise false.</returns>
    public override bool Equals(Instruction? other) => this.Equals(other as SimdMemoryImmediateInstruction);

    /// <summary>
    /// Determines whether this instruction is identical to another.
    /// </summary>
    /// <param name="other">The instruction to compare against.</param>
    /// <returns>True if they have the same type and value, otherwise false.</returns>
    public bool Equals(SimdMemoryImmediateInstruction? other) =>
        base.Equals(other)
        && other.Flags == this.Flags
        && other.Offset == this.Offset;

    /// <summary>
    /// Returns a simple hash code based on the value of the instruction.
    /// </summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), (int)this.Flags, (int)this.Offset);
}
