namespace WebAssembly.Instructions;

/// <summary>
/// What the tests of the table instructions of the bulk memory proposal have in common.  The specification tests cover
/// what the instructions do in depth; these cover the encoding and the pieces of the object model around them.
/// </summary>
static class BulkTableTestHelper
{
    /// <summary>
    /// Creates a module with three functions that return 10, 11 and 12, a first table of 4 entries and a second one of 6,
    /// and functions that call through each table.
    /// </summary>
    public static Module CreateModule()
    {
        var module = new Module();
        module.Types.Add(new WebAssemblyType { Returns = [WebAssemblyValueType.Int32] });
        module.Types.Add(new WebAssemblyType { Parameters = [WebAssemblyValueType.Int32], Returns = [WebAssemblyValueType.Int32] });

        for (var value = 10; value <= 12; value++)
        {
            module.Functions.Add(new Function(0));
            module.Codes.Add(new FunctionBody(new Int32Constant(value), new End()));
        }

        module.Tables.Add(new Table(4, 4));
        module.Tables.Add(new Table(6, 6));

        AddCall(module, nameof(BulkTableExports.CallFirst), 0);
        AddCall(module, nameof(BulkTableExports.CallSecond), 1);

        return module;
    }

    private static void AddCall(Module module, string name, uint table)
    {
        module.Functions.Add(new Function(1));
        module.Exports.Add(new Export(name, (uint)module.Functions.Count - 1));
        module.Codes.Add(new FunctionBody(
            new LocalGet(0),
            new CallIndirect(0) { TableIndex = table },
            new End()));
    }
}

/// <summary>
/// The exports of the modules that the tests of the table instructions of the bulk memory proposal compile.
/// </summary>
public abstract class BulkTableExports
{
    /// <summary>
    /// Calls the function at an index of the first table.
    /// </summary>
    public abstract int CallFirst(int index);

    /// <summary>
    /// Calls the function at an index of the second table.
    /// </summary>
    public abstract int CallSecond(int index);

    /// <summary>
    /// Runs the instruction under test with these operands.
    /// </summary>
    public abstract void Test(int destination, int source, int length);

    /// <summary>
    /// Discards the element segment.
    /// </summary>
    public abstract void Drop();
}
