namespace WebAssembly;

/// <summary>
/// The standard section identifiers.
/// </summary>
public enum Section : byte
{
    /// <summary>
    /// Indicates a non-standard custom section.
    /// </summary>
    None,
    /// <summary>
    /// Function signature declarations.
    /// </summary>
    Type,
    /// <summary>
    /// Import declarations.
    /// </summary>
    Import,
    /// <summary>
    /// Function declarations.
    /// </summary>
    Function,
    /// <summary>
    /// Indirect function table and other tables.
    /// </summary>
    Table,
    /// <summary>
    /// Memory attributes.
    /// </summary>
    Memory,
    /// <summary>
    /// Global declarations.
    /// </summary>
    Global,
    /// <summary>
    /// Exports.
    /// </summary>
    Export,
    /// <summary>
    /// Start function declaration.
    /// </summary>
    Start,
    /// <summary>
    /// Elements section.
    /// </summary>
    Element,
    /// <summary>
    /// Function bodies (code).
    /// </summary>
    Code,
    /// <summary>
    /// Data segments.
    /// </summary>
    Data,
    /// <summary>
    /// The number of data segments, declared ahead of the code that refers to them.
    /// </summary>
    DataCount
}

static class SectionExtensions
{
    public static bool IsValid(this Section section) => section <= Section.DataCount;

    /// <summary>
    /// The place of a section in the order that the sections of a module have to keep.  It follows the identifiers, except that
    /// the data count section, which was added later and so has the highest one, belongs between the element and code sections.
    /// </summary>
    public static int Position(this Section section) => section == Section.DataCount
        ? (int)Section.Element * 2 + 1
        : (int)section * 2;
}
