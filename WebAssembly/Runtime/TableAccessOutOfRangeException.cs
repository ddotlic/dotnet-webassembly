namespace WebAssembly.Runtime;

/// <summary>
/// Describes an exception where a range of table entries was accessed that does not fit within the table, or within the element segment it is copied from.
/// </summary>
/// <param name="index">The index of the first entry that was attempted to be accessed.</param>
/// <param name="length">The number of entries to be accessed.</param>
public class TableAccessOutOfRangeException(uint index, uint length)
    : RuntimeException($"Attempted to access {length} table entries starting at index {index}, which would have exceeded what is available.")
{

    /// <summary>
    /// The index of the first entry that was attempted to be accessed.
    /// </summary>
    public uint Index { get; } = index;

    /// <summary>
    /// The number of entries to be accessed.
    /// </summary>
    public uint Length { get; } = length;
}
