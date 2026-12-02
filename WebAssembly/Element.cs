using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using WebAssembly.Instructions;

namespace WebAssembly;

/// <summary>
/// The elements section allows a module to initialize (at instantiation time) the elements of any imported or internally-defined table with any other definition in the module.
/// </summary>
public class Element
{
    /// <summary>
    /// The table index.
    /// </summary>
    public uint Index { get; set; }

    /// <summary>
    /// How the segment is used: written to its table at instantiation (the default), kept for <see cref="TableInit"/>, or only declaring functions.
    /// <see cref="Index"/> and <see cref="InitializerExpression"/> only apply to an active segment.
    /// </summary>
    public ElementMode Mode { get; set; }

    /// <summary>
    /// The contents written as reference expressions instead of function indices: a function index stands for "ref.func", null for "ref.null".
    /// When set, it takes the place of <see cref="Elements"/>.
    /// </summary>
    public IList<uint?>? References { get; set; }

    private const byte FunctionReferenceType = 0x70;
    private const byte ReferenceFunction = 0xd2;
    private const byte ReferenceNull = 0xd0;

    /// <summary>
    /// Reads one entry of a segment whose contents are expressions: "ref.func" with a function index, or "ref.null".
    /// </summary>
    internal static uint? ReadReference(Reader reader)
    {
        var preExpressionOffset = reader.Offset;
        uint? result;
        switch (reader.ReadByte())
        {
            case ReferenceFunction:
                result = reader.ReadVarUInt32();
                break;
            case ReferenceNull:
                if (reader.ReadByte() != FunctionReferenceType)
                    throw new ModuleLoadException("The only null reference an element segment can hold is a function reference.", preExpressionOffset);
                result = null;
                break;
            default:
                throw new ModuleLoadException("An element expression has to be ref.func or ref.null.", preExpressionOffset);
        }

        if (reader.ReadByte() != (byte)OpCode.End)
            throw new ModuleLoadException("An element expression has to be a single instruction followed by end.", preExpressionOffset);

        return result;
    }

    /// <summary>
    /// Reads what follows the kind of every segment but the plainest: the kind of its elements, or the type of its expressions.
    /// </summary>
    internal static void ReadContentType(Reader reader, bool usesExpressions)
    {
        var preTypeOffset = reader.Offset;
        var type = reader.ReadByte();
        if (usesExpressions)
        {
            if (type != FunctionReferenceType)
                throw new ModuleLoadException($"The only supported element segment reference type is a function reference, found {type}.", preTypeOffset);
        }
        else if (type != 0)
        {
            throw new ModuleLoadException("Spec only recognizes an element kind of 0.", preTypeOffset);
        }
    }

    [DebuggerBrowsable(DebuggerBrowsableState.Never)] //Wrapped by a property
    private IList<Instruction>? initializerExpression;

    /// <summary>
    /// An initializer expression that computes the offset at which to place the elements.
    /// </summary>
    /// <exception cref="ArgumentNullException">Value cannot be set to null.</exception>
    public IList<Instruction> InitializerExpression
    {
        get => this.initializerExpression ??= [];
        set => this.initializerExpression = value ?? throw new ArgumentNullException(nameof(value));
    }

    [DebuggerBrowsable(DebuggerBrowsableState.Never)] //Wrapped by a property
    private IList<uint>? elements;

    /// <summary>
    /// A sequence of function indices.
    /// </summary>
    /// <exception cref="ArgumentNullException">Value cannot be set to null.</exception>
    public IList<uint> Elements
    {
        get => this.elements ??= [];
        set => this.elements = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>
    /// Creates a new <see cref="Element"/> instance.
    /// </summary>
    public Element()
    {
    }

    /// <summary>
    /// Creates a new <see cref="Element"/> instance with the provided elements.
    /// </summary>
    /// <param name="offset">The zero-based offset from the start of the table where <paramref name="elements"/> are placed, retained as the <see cref="InitializerExpression"/>.</param>
    /// <param name="elements">The table entries.</param>
    public Element(uint offset, params uint[] elements)
        : this(offset, (IList<uint>)elements)
    {
    }

    /// <summary>
    /// Creates a new <see cref="Element"/> instance with the provided elements.
    /// </summary>
    /// <param name="offset">The zero-based offset from the start of the table where <paramref name="elements"/> are placed, retained as the <see cref="InitializerExpression"/>.</param>
    /// <param name="elements">The table entries.</param>
    public Element(uint offset, IList<uint> elements)
    {
        this.initializerExpression =
        [
            new Int32Constant(offset),
            new End(),
        ];
        this.elements = elements;
    }

    private void ReadInitializerExpression(Reader reader)
    {
        this.initializerExpression = Instruction.ParseInitializerExpression(reader).ToList();
    }

    internal Element(Reader reader)
    {
        // The kind is three flags: 1 for a segment that is not active, 2 for an explicit table index (if active) or for
        // a declarative segment (if not), and 4 for contents that are expressions instead of function indices.
        var preKindOffset = reader.Offset;
        var kind = reader.ReadVarUInt32();
        if (kind > 7)
            throw new ModuleLoadException($"Element segment kind of {kind} is not recognized.", preKindOffset);

        var usesExpressions = (kind & 4) != 0;
        if ((kind & 1) == 0)
        {
            this.Mode = ElementMode.Active;
            this.Index = (kind & 2) != 0 ? reader.ReadVarUInt32() : 0;
            this.ReadInitializerExpression(reader);
        }
        else
        {
            this.Mode = (kind & 2) != 0 ? ElementMode.Declarative : ElementMode.Passive;
        }

        if ((kind & 3) != 0)
            ReadContentType(reader, usesExpressions);

        var count = checked((int)reader.ReadVarUInt32());
        if (usesExpressions)
        {
            var references = new List<uint?>();
            this.References = references;

            for (var i = 0; i < count; i++)
                references.Add(ReadReference(reader));
        }
        else
        {
            var elements = this.elements = [];

            for (var i = 0; i < count; i++)
                elements.Add(reader.ReadVarUInt32());
        }
    }

    /// <summary>
    /// Expresses the value of this instance as a string.
    /// </summary>
    /// <returns>A string representation of this instance.</returns>
    public override string ToString() => $"{Index}: {InitializerExpression.Count} ({Elements.Count})";

    internal void WriteTo(Writer writer)
    {
        var references = this.References;
        var kind = references != null ? 4u : 0;
        switch (this.Mode)
        {
            case ElementMode.Active:
                if (this.Index != 0)
                    kind |= 2;
                break;
            case ElementMode.Passive:
                kind |= 1;
                break;
            case ElementMode.Declarative:
                kind |= 3;
                break;
        }

        writer.WriteVar(kind);

        if (this.Mode == ElementMode.Active)
        {
            if (this.Index != 0)
                writer.WriteVar(this.Index);

            foreach (var instruction in this.InitializerExpression)
                instruction.WriteTo(writer);
        }

        if ((kind & 3) != 0)
            writer.Write(references != null ? FunctionReferenceType : (byte)0);

        if (references != null)
        {
            writer.WriteVar((uint)references.Count);
            foreach (var reference in references)
            {
                if (reference is uint function)
                {
                    writer.Write(ReferenceFunction);
                    writer.WriteVar(function);
                }
                else
                {
                    writer.Write(ReferenceNull);
                    writer.Write(FunctionReferenceType);
                }

                writer.Write((byte)OpCode.End);
            }
        }
        else
        {
            writer.WriteVar((uint)this.Elements.Count);
            foreach (var element in this.Elements)
                writer.WriteVar(element);
        }
    }
}
