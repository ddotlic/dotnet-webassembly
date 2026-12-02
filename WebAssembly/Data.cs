using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace WebAssembly;

/// <summary>
/// The data section declares the initialized data that is loaded into the linear memory.
/// </summary>
public class Data
{
    /// <summary>
    /// The linear memory index (always 0 in the initial version of WebAssembly).
    /// </summary>
    public uint Index { get; set; }

    /// <summary>
    /// The leading value of a segment that names its memory; without it (a value of 0), the segment targets the first one.
    /// </summary>
    private const uint HasMemoryIndex = 2;

    /// <summary>
    /// The leading value of a passive segment, which is followed by its bytes alone.
    /// </summary>
    private const uint Passive = 1;

    /// <summary>
    /// A passive segment is not written to a linear memory when the module is instantiated.  It is there for <see cref="Instructions.MemoryInit"/> to copy from, until <see cref="Instructions.DataDrop"/> discards it.
    /// It has no memory and no offset: <see cref="Index"/> and <see cref="InitializerExpression"/> are not written, and are left at their defaults when read.
    /// </summary>
    public bool IsPassive { get; set; }

    [DebuggerBrowsable(DebuggerBrowsableState.Never)] //Wrapped by a property
    private IList<Instruction>? initializerExpression;

    /// <summary>
    /// An <see cref="WebAssemblyValueType.Int32"/> initializer expression that computes the offset at which to place the data.
    /// </summary>
    /// <exception cref="ArgumentNullException">Value cannot be set to null.</exception>
    public IList<Instruction> InitializerExpression
    {
        get => this.initializerExpression ??= [];
        set => this.initializerExpression = value ?? throw new ArgumentNullException(nameof(value));
    }

    [DebuggerBrowsable(DebuggerBrowsableState.Never)] //Wrapped by a property
    private IList<byte>? rawData;

    /// <summary>
    /// Raw data in byte form.
    /// </summary>
    /// <exception cref="ArgumentNullException">Value cannot be set to null.</exception>
    public IList<byte> RawData
    {
        get => this.rawData ??= [];
        set => this.rawData = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>
    /// Creates a new <see cref="Data"/> instance.
    /// </summary>
    public Data()
    {
    }

    internal Data(Reader reader)
    {
        var startingOffset = reader.Offset;
        var kind = reader.ReadVarUInt32();
        if (kind is not 0 and not Passive and not HasMemoryIndex)
            throw new ModuleLoadException($"Data segment kind of {kind} is not supported.", startingOffset);

        this.IsPassive = kind == Passive;
        if (!this.IsPassive)
        {
            this.Index = kind == 0 ? 0 : reader.ReadVarUInt32();
            this.initializerExpression = Instruction.ParseInitializerExpression(reader).ToList();
        }

        this.rawData = reader.ReadBytes(reader.ReadVarUInt32());
    }

    /// <summary>
    /// Expresses the value of this instance as a string.
    /// </summary>
    /// <returns>A string representation of this instance.</returns>
    public override string ToString() => $"Index: {Index}, Length: {rawData?.Count}";

    internal void WriteTo(Writer writer)
    {
        if (this.IsPassive)
        {
            writer.WriteVar(Passive);
        }
        else
        {
            // For the first memory, the index of 0 written below is at once the leading value that says none follows.
            if (this.Index != 0)
                writer.WriteVar(HasMemoryIndex);

            writer.WriteVar(this.Index);
            foreach (var instruction in this.InitializerExpression)
                instruction.WriteTo(writer);
        }

        writer.WriteVar((uint)this.RawData.Count);
        if (this.RawData is byte[] bytes)
        {
            writer.Write(bytes);
        }
        else
        {
            foreach (var b in this.RawData)
                writer.Write(b);
        }
    }
}
