using System;
using System.Linq;
using System.Reflection;

namespace WebAssembly.Runtime;

/// <summary>
/// An array-like structure representing a table import/export, which for the initial specification of WebAssembly is always a function list.
/// Its behavior mimics the JavaScript version, where the import object is actually modified by the instantiation process.
/// </summary>
public class FunctionTable : TableImport
{
    internal static readonly RegeneratingWeakReference<MethodInfo> IndexGetter = new(() =>
        typeof(FunctionTable)
           .GetTypeInfo()
           .DeclaredProperties
           .First(prop => prop.GetIndexParameters().Length > 0)
           .GetMethod!
        );

    internal static readonly RegeneratingWeakReference<MethodInfo> IndexSetter = new(() =>
        typeof(FunctionTable)
           .GetTypeInfo()
           .DeclaredProperties
           .First(prop => prop.GetIndexParameters().Length > 0)
           .SetMethod!
        );

    internal static readonly RegeneratingWeakReference<MethodInfo> LengthGetter = new(() =>
        typeof(FunctionTable)
        .GetTypeInfo()
        .GetDeclaredProperty(nameof(Length))!
        .GetMethod!
        );

    internal static readonly RegeneratingWeakReference<MethodInfo> GrowMethod = new(() =>
        typeof(FunctionTable)
        .GetTypeInfo()
        .GetDeclaredMethod(nameof(Grow))!
        );

    /// <summary>
    /// Always <see cref="ElementType.FunctionReference"/>.
    /// </summary>
    public sealed override ElementType Element => ElementType.FunctionReference;

    /// <summary>
    /// The initial number of elements.
    /// </summary>
    public uint Initial { get; }

    /// <summary>
    /// The maximum number of elements the table is allowed to grow to.
    /// </summary>
    public uint? Maximum { get; }

    /// <summary>
    /// Creates a new <see cref="FunctionTable"/> with the provided initial size with no maximum.
    /// </summary>
    /// <param name="initial">The initial number of elements.</param>
    public FunctionTable(uint initial)
        : this(initial, null)
    {
    }

    /// <summary>
    /// Creates a new <see cref="FunctionTable"/> with the provided initial and maximum size.
    /// </summary>
    /// <param name="initial">The initial number of elements.</param>
    /// <param name="maximum">The maximum number of elements the table is allowed to grow to.</param>
    /// <exception cref="ArgumentException"><paramref name="initial"/> cannot exceed <paramref name="maximum"/>.</exception>
    public FunctionTable(uint initial, uint? maximum)
    {
        if (initial > maximum.GetValueOrDefault(uint.MaxValue))
            throw new ArgumentException("initial cannot exceed maximum.", nameof(initial));

        this.Initial = initial;
        this.Maximum = maximum;
        this.delegates = new Delegate[initial];
    }

    private Delegate?[] delegates;

    /// <summary>
    /// Gets or sets the delegate at the indicated index.  The first time a delegate is provided, it locks in the type for any future reassignments.
    /// </summary>
    /// <param name="index">The index within the table to target.</param>
    /// <returns>The delegate at that index, which may be null.</returns>
    /// <exception cref="IndexOutOfRangeException"><paramref name="index"/> does not fall within the range of the table.</exception>
    /// <exception cref="ArgumentException">The delegate is expected to be of a different type than supplied.</exception>
    /// <remarks>Delegate types set by the compiler come from the provided (or default) <see cref="CompilerConfiguration"/>.</remarks>
    public Delegate? this[int index]
    {
        get => this.delegates[index];
        set => this.delegates[index] = value;
    }

    /// <summary>
    /// Gets the current size of the table.
    /// </summary>
    public uint Length => (uint)this.delegates.Length;

    /// <summary>
    /// Increases the size of the instance by a specified number of elements.
    /// </summary>
    /// <param name="number">The number of elements you want to grow the table by.</param>
    /// <returns>The previous length of the table.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="number"/>, when added to <see cref="Length"/>, would exceed the defined <see cref="Maximum"/>.
    /// </exception>
    /// <exception cref="OverflowException"><paramref name="number"/> added to the current size exceeds <see cref="int.MaxValue"/>.</exception>
    public uint Grow(uint number)
    {
        var oldSize = this.Length;
        var newSize = checked(oldSize + number);

        if (newSize > this.Maximum.GetValueOrDefault(uint.MaxValue))
            throw new ArgumentOutOfRangeException(nameof(number), $"{nameof(number)}, when added to {nameof(Length)}, would exceed the defined {nameof(Maximum)}.");

        var checkedSize = checked((int)newSize);
        Array.Resize(ref delegates, checkedSize);

        return oldSize;
    }

    /// <summary>
    /// Copies a range of entries from another table, which may be this one, as the "table.copy" instruction does.
    /// The ranges may overlap.
    /// </summary>
    /// <param name="source">The table to copy from.</param>
    /// <param name="destinationIndex">The index within this table to copy to.</param>
    /// <param name="sourceIndex">The index within <paramref name="source"/> to copy from.</param>
    /// <param name="count">The number of entries to copy.</param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> cannot be null.</exception>
    /// <exception cref="TableAccessOutOfRangeException">One of the ranges does not fit within its table; nothing was copied.</exception>
    public void CopyFrom(FunctionTable source, uint destinationIndex, uint sourceIndex, uint count)
    {
        ArgumentNullException.ThrowIfNull(source, nameof(source));

        CheckRange(sourceIndex, count, source.Length);
        CheckRange(destinationIndex, count, this.Length);

        Array.Copy(source.delegates, sourceIndex, this.delegates, destinationIndex, count);
    }

    /// <summary>
    /// Copies a range of entries from an array of functions, as the "table.init" instruction does from an element segment.
    /// </summary>
    /// <param name="source">The functions to copy from; null stands for an empty array.</param>
    /// <param name="destinationIndex">The index within this table to copy to.</param>
    /// <param name="sourceIndex">The index within <paramref name="source"/> to copy from.</param>
    /// <param name="count">The number of entries to copy.</param>
    /// <exception cref="TableAccessOutOfRangeException">One of the ranges does not fit; nothing was copied.</exception>
    public void CopyFrom(Delegate?[]? source, uint destinationIndex, uint sourceIndex, uint count)
    {
        CheckRange(sourceIndex, count, (uint)(source?.Length ?? 0));
        CheckRange(destinationIndex, count, this.Length);

        if (count != 0)
            Array.Copy(source!, sourceIndex, this.delegates, destinationIndex, count);
    }

    private static void CheckRange(uint index, uint count, uint length)
    {
        // An empty range may sit where its table ends, but not beyond.  Added as 64-bit values, they cannot overflow.
        if ((ulong)index + count > length)
            throw new TableAccessOutOfRangeException(index, count);
    }
}
