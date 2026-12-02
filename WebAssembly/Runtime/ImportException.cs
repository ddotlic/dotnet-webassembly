using System;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;

namespace WebAssembly.Runtime;

/// <summary>
/// Indicates that something provided as an import doesn't match the type expected by the WASM.
/// </summary>
public class ImportException : RuntimeException
{
    /// <summary>
    /// Creates a new <see cref="ImportException"/> with a default message.
    /// </summary>
    public ImportException()
        : base("Import type did not match the expected type.")
    {
    }

    /// <summary>
    /// Creates a new <see cref="ImportException"/> with a default message.
    /// </summary>
    public ImportException(string message)
        : base(message)
    {
    }

    internal static void EmitTryCast(ILGenerator il, Type target)
    {
        il.Emit(OpCodes.Isinst, target);
        il.Emit(OpCodes.Dup);

        var typeCheckPassed = il.DefineLabel();
        il.Emit(OpCodes.Brtrue, typeCheckPassed);

        il.Emit(OpCodes.Newobj, typeof(ImportException).GetTypeInfo().DeclaredConstructors.First(c => c.GetParameters().Length == 0));
        il.Emit(OpCodes.Throw);

        il.MarkLabel(typeCheckPassed);
    }

    /// <summary>
    /// Emits a check that the memory on top of the stack, which stays there, fits the limits an import declares for it:
    /// it has to be at least as large as the minimum and, where a maximum is declared, not able to grow beyond it.
    /// </summary>
    internal static void EmitMemoryLimitsCheck(ILGenerator il, ResizableLimits limits, string module, string field)
    {
        var mismatch = il.DefineLabel();
        var matched = il.DefineLabel();

        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Call, typeof(UnmanagedMemory).GetTypeInfo().GetDeclaredProperty(nameof(UnmanagedMemory.Current))!.GetMethod!);
        Instructions.Int32Constant.Emit(il, (int)limits.Minimum);
        il.Emit(OpCodes.Blt_Un, mismatch);

        if (limits.Maximum is uint maximum)
        {
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Call, typeof(UnmanagedMemory).GetTypeInfo().GetDeclaredProperty(nameof(UnmanagedMemory.Maximum))!.GetMethod!);
            Instructions.Int32Constant.Emit(il, (int)maximum);
            il.Emit(OpCodes.Bgt_Un, mismatch);
        }

        il.Emit(OpCodes.Br, matched);

        il.MarkLabel(mismatch);
        il.Emit(OpCodes.Ldstr, $"Import for {module}::{field} is a memory that does not fit the declared limits ({limits}).");
        il.Emit(OpCodes.Newobj, typeof(ImportException).GetTypeInfo().DeclaredConstructors.First(c =>
        {
            var parms = c.GetParameters();
            return parms.Length == 1 && parms[0].ParameterType == typeof(string);
        }));
        il.Emit(OpCodes.Throw);

        il.MarkLabel(matched);
    }

    /// <summary>
    /// Emits a check that the table on top of the stack, which stays there, fits the limits an import declares for it:
    /// it has to be at least as large as the minimum and, where a maximum is declared, have one that is no larger.
    /// </summary>
    internal static void EmitTableLimitsCheck(ILGenerator il, ResizableLimits limits, string module, string field)
    {
        var mismatch = il.DefineLabel();
        var matched = il.DefineLabel();

        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Call, FunctionTable.LengthGetter);
        Instructions.Int32Constant.Emit(il, (int)limits.Minimum);
        il.Emit(OpCodes.Blt_Un, mismatch);

        if (limits.Maximum is uint maximum)
        {
            // A table without a maximum can grow without bound, which an import that declares one does not accept.
            var actual = il.DeclareLocal(typeof(uint?));
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Call, typeof(FunctionTable).GetTypeInfo().GetDeclaredProperty(nameof(FunctionTable.Maximum))!.GetMethod!);
            il.Emit(OpCodes.Stloc, actual);
            il.Emit(OpCodes.Ldloca, actual);
            il.Emit(OpCodes.Call, typeof(uint?).GetTypeInfo().GetDeclaredProperty(nameof(Nullable<uint>.HasValue))!.GetMethod!);
            il.Emit(OpCodes.Brfalse, mismatch);
            il.Emit(OpCodes.Ldloca, actual);
            il.Emit(OpCodes.Call, typeof(uint?).GetTypeInfo().GetDeclaredMethods(nameof(Nullable<uint>.GetValueOrDefault)).First(m => m.GetParameters().Length == 0));
            Instructions.Int32Constant.Emit(il, (int)maximum);
            il.Emit(OpCodes.Bgt_Un, mismatch);
        }

        il.Emit(OpCodes.Br, matched);

        il.MarkLabel(mismatch);
        il.Emit(OpCodes.Ldstr, $"Import for {module}::{field} is a table that does not fit the declared limits ({limits}).");
        il.Emit(OpCodes.Newobj, typeof(ImportException).GetTypeInfo().DeclaredConstructors.First(c =>
        {
            var parms = c.GetParameters();
            return parms.Length == 1 && parms[0].ParameterType == typeof(string);
        }));
        il.Emit(OpCodes.Throw);

        il.MarkLabel(matched);
    }
}
