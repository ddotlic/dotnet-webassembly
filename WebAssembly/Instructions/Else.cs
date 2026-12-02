using System.Reflection.Emit;
using WebAssembly.Runtime;
using WebAssembly.Runtime.Compilation;

namespace WebAssembly.Instructions;

/// <summary>
/// Marks the else block of an <see cref="If"/>.
/// </summary>
public class Else : SimpleInstruction
{
    /// <summary>
    /// Always <see cref="OpCode.Else"/>.
    /// </summary>
    public sealed override OpCode OpCode => OpCode.Else;

    /// <summary>
    /// Creates a new  <see cref="Else"/> instance.
    /// </summary>
    public Else()
    {
    }

    internal sealed override void Compile(CompilationContext context)
    {
        var blockType = context.Depth.Count == 0 ? BlockType.Empty : context.Depth.Peek().Type;

        if (blockType.TryToValueType(out var expectedType))
        {
            context.PopStackNoReturn(OpCode.Else, expectedType);
        }

        // The first branch has to leave exactly its result behind, so that the second starts where the first did.
        if (context.Stack.Count != context.CurrentBlockInitialStackSize)
            throw new StackSizeIncorrectException(OpCode.Else, context.CurrentBlockInitialStackSize, context.Stack.Count);

        if (context.TakePendingElse() is not { } otherwise)
            throw new OpCodeCompilationException(OpCode.Else, "can only follow the first branch of an if.");

        context.Emit(OpCodes.Br, context.Labels[checked((uint)context.Depth.Count) - 1]);
        context.MarkLabel(otherwise);

        //Else-block is reachable even if the then-block is unreachable
        context.MarkReachable();
    }
}
