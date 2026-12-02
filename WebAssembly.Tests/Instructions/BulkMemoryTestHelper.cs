using System.IO;
using System.Runtime.InteropServices;
using WebAssembly.Runtime;

namespace WebAssembly.Instructions;

/// <summary>
/// What the tests of the bulk memory instructions have in common.
/// </summary>
static class BulkMemoryTestHelper
{
    public const int PageSize = (int)Memory.PageSize;

    public static readonly WebAssemblyValueType[] ThreeInt32 =
    [
        WebAssemblyValueType.Int32,
        WebAssemblyValueType.Int32,
        WebAssemblyValueType.Int32,
    ];

    /// <summary>
    /// Adds an exported function that returns nothing.
    /// </summary>
    public static void AddFunction(this Module module, string name, WebAssemblyValueType[] parameters, params Instruction[] code)
    {
        module.Types.Add(new WebAssemblyType { Parameters = parameters });
        module.Functions.Add(new Function((uint)module.Types.Count - 1));
        module.Exports.Add(new Export(name, (uint)module.Functions.Count - 1));
        module.Codes.Add(new FunctionBody(code));
    }

    /// <summary>
    /// Adds an exported function that passes its three parameters on to an instruction.
    /// </summary>
    public static void AddFunction(this Module module, string name, Instruction instruction) => module.AddFunction(name, ThreeInt32,
        new LocalGet(0),
        new LocalGet(1),
        new LocalGet(2),
        instruction,
        new End());

    /// <summary>
    /// The binary form of a module whose last section is the code of a single function, so that the bytes of
    /// <paramref name="code"/> are at its end, after the size of the function body and its count of locals.
    /// </summary>
    public static byte[] Body(params Instruction[] code) => ToBinary(WithBody(code));

    public static Module WithBody(params Instruction[] code)
    {
        var module = new Module();
        module.Types.Add(new WebAssemblyType());
        module.Functions.Add(new Function());
        module.Codes.Add(new FunctionBody(code));
        return module;
    }

    public static byte[] ToBinary(Module module)
    {
        using var memory = new MemoryStream();
        module.WriteToBinary(memory);
        return memory.ToArray();
    }

    public static byte[] ReadBytes(UnmanagedMemory memory, int offset, int length)
    {
        var result = new byte[length];
        Marshal.Copy(memory.Start + offset, result, 0, length);
        return result;
    }

    public static void WriteBytes(UnmanagedMemory memory, int offset, params byte[] bytes) => Marshal.Copy(bytes, 0, memory.Start + offset, bytes.Length);
}

/// <summary>
/// The exports of the modules that the tests of the bulk memory instructions compile.
/// </summary>
public abstract class BulkMemoryExports
{
    /// <summary>
    /// The memory of index 0.
    /// </summary>
    public abstract UnmanagedMemory First { get; }

    /// <summary>
    /// The memory of index 1.
    /// </summary>
    public abstract UnmanagedMemory Second { get; }

    /// <summary>
    /// Runs the instruction under test with these operands.
    /// </summary>
    public abstract void Test(int address, int value, int length);
}
