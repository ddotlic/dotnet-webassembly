using System;
using System.Reflection.Emit;
using WebAssembly.Runtime.Compilation;

namespace WebAssembly.Instructions;

/// <summary>
/// Produce the value of an f32 immediate.
/// </summary>
public class Float32Constant : Constant<float>
{
    /// <summary>
    /// Always <see cref="OpCode.Float32Constant"/>.
    /// </summary>
    public sealed override OpCode OpCode => OpCode.Float32Constant;

    /// <summary>
    /// Creates a new <see cref="Float32Constant"/> instance.
    /// </summary>
    public Float32Constant()
    {
    }

    /// <summary>
    /// Creates a new <see cref="Float32Constant"/> instance with the provided value.
    /// </summary>
    /// <param name="value">The value of the constant.  This is passed to the <see cref="Constant{T}.Value"/> property.</param>
    public Float32Constant(float value) : base(value)
    {
    }

    /// <summary>
    /// Creates a new <see cref="Float32Constant"/> instance from binary data.
    /// </summary>
    /// <param name="reader">The source of binary data.</param>
    internal Float32Constant(Reader reader)
    {
        Value = reader.ReadFloat32();
    }

    internal sealed override void WriteTo(Writer writer)
    {
        writer.Write((byte)OpCode.Float32Constant);
        writer.Write(this.Value);
    }

    private const int QuietBit = 0x00400000;

    internal sealed override void Compile(CompilationContext context)
    {
        context.Stack.Push(WebAssemblyValueType.Float32);

        var bits = BitConverter.SingleToInt32Bits(this.Value);
        if (float.IsNaN(this.Value) && (bits & QuietBit) == 0)
        {
            // The JIT keeps 32-bit floating point literals as 64-bit values, and widening a signalling NaN quiets it.
            // The value is therefore made from its bit pattern, out of line so that it cannot be folded back into a literal.
            context.Emit(OpCodes.Ldc_I4, bits);
            context.Emit(OpCodes.Call, context[HelperMethod.Float32FromBitsUnfolded, (helper, c) =>
            {
                var builder = c.CheckedExportsBuilder.DefineMethod(
                    "☣ Float32FromBitsUnfolded",
                    CompilationContext.HelperMethodAttributes,
                    typeof(float),
                    [
                        typeof(int),
                    ]
                    );
                builder.SetImplementationFlags(System.Reflection.MethodImplAttributes.NoInlining);

                var il = builder.GetILGenerator();
                il.Emit(OpCodes.Ldarga_S, (byte)0);
                il.Emit(OpCodes.Ldind_R4);
                il.Emit(OpCodes.Ret);

                return builder;
            }]);
            return;
        }

        context.Emit(OpCodes.Ldc_R4, this.Value);
    }
}
