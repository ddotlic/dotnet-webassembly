using System.Reflection.Emit;
using WebAssembly.Runtime;
using WebAssembly.Runtime.Compilation;

namespace WebAssembly.Instructions;

/// <summary>
/// Common features of the instructions that write a whole range of linear memory: <see cref="MemoryCopy"/>, <see cref="MemoryFill"/> and <see cref="MemoryInit"/>.
/// </summary>
public abstract class BulkMemoryInstruction : MiscellaneousInstruction
{
    private static readonly WebAssemblyValueType?[] operands =
    [
        WebAssemblyValueType.Int32,
        WebAssemblyValueType.Int32,
        WebAssemblyValueType.Int32,
    ];

    private protected BulkMemoryInstruction()
    {
    }

    /// <summary>
    /// Takes the operands that these instructions have in common off the validation stack: the address of the range to write,
    /// a value that each instruction gives its own meaning, and the length of the range.
    /// </summary>
    private protected void PopOperands(CompilationContext context) => context.PopStackNoReturn(this.OpCode, operands, operands.Length);

    /// <summary>
    /// Emits the check of a range against the size of what it is in.  The address, the length and that size are on the stack,
    /// and none of them remain.
    /// </summary>
    private protected static void EmitRangeCheck(ILGenerator il, CompilationContext context) =>
        il.Emit(OpCodes.Call, context[HelperMethod.RangeCheckBulk, CreateRangeCheck]);

    /// <summary>
    /// Emits the native address of a byte in a linear memory, from the arguments that hold the memory and the address within it.
    /// </summary>
    private protected static void EmitNativeAddress(ILGenerator il, int memoryArgument, int addressArgument)
    {
        il.EmitLoadArg(memoryArgument);
        il.Emit(OpCodes.Call, UnmanagedMemory.StartGetter);
        il.EmitLoadArg(addressArgument);
        il.Emit(OpCodes.Conv_U);
        il.Emit(OpCodes.Add);
    }

    private static MethodBuilder CreateRangeCheck(HelperMethod helper, CompilationContext context)
    {
        var builder = context.CheckedExportsBuilder.DefineMethod(
            $"☣ {helper}",
            CompilationContext.HelperMethodAttributes,
            typeof(void),
            [
                typeof(uint), //Address
                typeof(uint), //Length
                typeof(uint), //Size of what the range is in
            ]
            );

        // The range checks of loads and stores do not fit here: the length is only known when the instruction runs, and a
        // range that ends where the memory ends is in bounds even when it is empty.  Added as 64-bit values, the address
        // and the length cannot overflow.
        var il = builder.GetILGenerator();
        var inRange = il.DefineLabel();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Conv_U8);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Conv_U8);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Conv_U8);
        il.Emit(OpCodes.Ble_Un_S, inRange);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Newobj, typeof(MemoryAccessOutOfRangeException).GetConstructor([typeof(uint), typeof(uint)])!);
        il.Emit(OpCodes.Throw);
        il.MarkLabel(inRange);
        il.Emit(OpCodes.Ret);

        return builder;
    }
}
