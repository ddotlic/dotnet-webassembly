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

    /// <summary>
    /// The index of the linear memory to access, 0 unless the module has more than one.
    /// </summary>
    public uint MemoryIndex { get; set; }

    private protected SimdMemoryImmediateInstruction()
    {
    }

    private protected SimdMemoryImmediateInstruction(Reader reader)
    {
        (Flags, MemoryIndex) = ReadFlags(reader);
        Offset = reader.ReadVarUInt32();
    }

    internal sealed override void WriteTo(Writer writer)
    {
        base.WriteTo(writer);
        WriteFlags(writer, this.Flags, this.MemoryIndex);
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
        && other.Offset == this.Offset
        && other.MemoryIndex == this.MemoryIndex;

    /// <summary>
    /// Returns a simple hash code based on the value of the instruction.
    /// </summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode()
    => HashCode.Combine(HashCode.Combine(base.GetHashCode(), (int)this.Flags, (int)this.Offset), (int)this.MemoryIndex);
}
