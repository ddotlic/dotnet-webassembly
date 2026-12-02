namespace WebAssembly;

/// <summary>
/// Indicates how an <see cref="Element"/> segment is used.
/// </summary>
public enum ElementMode
{
    /// <summary>
    /// The segment is written to its table when the module is instantiated.
    /// </summary>
    Active,

    /// <summary>
    /// The segment is kept for <see cref="Instructions.TableInit"/> to copy from, until <see cref="Instructions.ElementDrop"/> discards it.
    /// </summary>
    Passive,

    /// <summary>
    /// The segment only declares functions that are referred to elsewhere; it is never copied anywhere.
    /// </summary>
    Declarative,
}
