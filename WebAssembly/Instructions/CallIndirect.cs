using System;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using WebAssembly.Runtime;
using WebAssembly.Runtime.Compilation;

namespace WebAssembly.Instructions;

/// <summary>
/// Call function indirectly.
/// </summary>
public class CallIndirect : Instruction, IEquatable<CallIndirect>
{
    /// <summary>
    /// Always <see cref="OpCode.CallIndirect"/>.
    /// </summary>
    public sealed override OpCode OpCode => OpCode.CallIndirect;

    /// <summary>
    /// The index of the type representing the function signature.
    /// </summary>
    public uint Type { get; set; }

    /// <summary>
    /// The index of the table that holds the function to call, 0 unless the module has more than one.
    /// </summary>
    public uint TableIndex { get; set; }

    /// <summary>
    /// The immediate as it was known while only one table could exist: reserved, and always 0.  It has since become <see cref="TableIndex"/>, which this mirrors.
    /// </summary>
    public byte Reserved
    {
        get => (byte)this.TableIndex;
        set => this.TableIndex = value;
    }

    /// <summary>
    /// Creates a new  <see cref="CallIndirect"/> instance.
    /// </summary>
    public CallIndirect()
    {
    }

    /// <summary>
    /// Creates a new  <see cref="CallIndirect"/> instance.
    /// </summary>
    /// <param name="type">The index of the type representing the function signature.</param>
    public CallIndirect(uint type)
    {
        this.Type = type;
    }

    internal CallIndirect(Reader reader)
    {
        Type = reader.ReadVarUInt32();
        TableIndex = reader.ReadVarUInt32();
    }

    internal sealed override void WriteTo(Writer writer)
    {
        writer.Write((byte)OpCode.CallIndirect);
        writer.WriteVar(this.Type);
        writer.WriteVar(this.TableIndex);
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj) => this.Equals(obj as CallIndirect);

    /// <summary>
    /// Determines whether this instruction is identical to another.
    /// </summary>
    /// <param name="other">The instruction to compare against.</param>
    /// <returns>True if they have the same type and value, otherwise false.</returns>
    public override bool Equals(Instruction? other) => this.Equals(other as CallIndirect);

    /// <summary>
    /// Determines whether this instruction is identical to another.
    /// </summary>
    /// <param name="other">The instruction to compare against.</param>
    /// <returns>True if they have the same type and value, otherwise false.</returns>
    public bool Equals(CallIndirect? other) =>
        other != null
        && other.Type == this.Type
        && other.TableIndex == this.TableIndex
        ;

    /// <summary>
    /// Returns a simple hash code based on the value of the instruction.
    /// </summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode() => HashCode.Combine((int)OpCode.CallIndirect, (int)this.Type, (int)this.TableIndex);

    internal sealed override void Compile(CompilationContext context)
    {
        var signature = context.CheckedTypes[this.Type];
        var paramTypes = signature.RawParameterTypes;
        var returnTypes = signature.RawReturnTypes;

        var stack = context.Stack;

        context.PopStackNoReturn(OpCode.CallIndirect, paramTypes.Cast<WebAssemblyValueType?>().Reverse().Prepend(WebAssemblyValueType.Int32), paramTypes.Length + 1);

        for (var i = 0; i < returnTypes.Length; i++)
            stack.Push(returnTypes[i]);

        context.EmitLoadThis();

        var table = context.GetTable(this.TableIndex);

        if (!context.DelegateRemappersByType.TryGetValue((signature.TypeIndex, this.TableIndex), out var remapper))
        {
            var parms = signature.ParameterTypes;
            var returns = signature.ReturnTypes;

            if (!context.DelegateInvokersByTypeIndex.TryGetValue(signature.TypeIndex, out var invoker))
            {
                var del = context.Configuration.GetDelegateForType(parms.Length, returns.Length) ??
                    throw new CompilerException($"Failed to get a delegate for type {signature}.");
                if (del.IsGenericType)
                    del = del.MakeGenericType([.. parms, .. returns]);
                context.DelegateInvokersByTypeIndex.Add(signature.TypeIndex, invoker = del.GetTypeInfo().GetDeclaredMethod(nameof(Action.Invoke))!);
            }

            context.DelegateRemappersByType.Add((signature.TypeIndex, this.TableIndex), remapper = context.CheckedExportsBuilder.DefineMethod(
                this.TableIndex == 0 ? $"🔁 {signature.TypeIndex}" : $"🔁 {signature.TypeIndex} {this.TableIndex}",
                MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig,
                returns.Length == 0 ? typeof(void) : returns[0],
                [.. parms, typeof(uint), context.CheckedExportsBuilder]
                ));

            var il = remapper.GetILGenerator();
            il.EmitLoadArg(parms.Length + 1);
            il.Emit(OpCodes.Ldfld, table);
            il.EmitLoadArg(parms.Length);
            il.Emit(OpCodes.Call, FunctionTable.IndexGetter);
            il.Emit(OpCodes.Castclass, invoker.DeclaringType!);

            for (var k = 0; k < parms.Length; k++)
                il.EmitLoadArg(k);

            il.Emit(OpCodes.Call, invoker);
            il.Emit(OpCodes.Ret);
        }

        context.Emit(OpCodes.Call, remapper);
    }
}
