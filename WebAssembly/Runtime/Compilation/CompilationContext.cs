using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using WebAssembly.Instructions;
using ILOpCode = System.Reflection.Emit.OpCode;

namespace WebAssembly.Runtime.Compilation;

internal sealed class CompilationContext(CompilerConfiguration configuration)
{
    private TypeBuilder? ExportsBuilder;
    private ILGenerator? generator;
    public readonly CompilerConfiguration Configuration = configuration;

    sealed class FunctionOuterBlock(BlockType type) : BlockTypeInstruction(type)
    {
        public override OpCode OpCode => OpCode.Return; // "Return" is the most accurate fake opcode for the outer block.

        internal override void Compile(CompilationContext context) => throw new NotSupportedException();
    }

    public void Reset(
        ILGenerator generator,
        Signature signature,
        WebAssemblyValueType[] locals
        )
    {
        this.generator = generator;
        this.Signature = signature;
        this.Locals = locals;

        this.Depth.Clear();
        {
            BlockType returnType;
            if (signature.RawReturnTypes.Length == 0)
            {
                returnType = BlockType.Empty;
            }
            else
            {
                returnType = signature.RawReturnTypes[0] switch
                {
                    WebAssemblyValueType.Int64 => BlockType.Int64,
                    WebAssemblyValueType.Float32 => BlockType.Float32,
                    WebAssemblyValueType.Float64 => BlockType.Float64,
                    _ => BlockType.Int32,
                };
            }
            this.Depth.Push(new FunctionOuterBlock(returnType));
        }
        this.Previous = OpCode.NoOperation;
        this.Labels.Clear();
        this.LoopLabels.Clear();
        this.Stack.Clear();
        this.branchValueLocals.Clear();
        this.BlockContexts.Clear();
        this.BlockContexts.Add(this.Depth.Count, new BlockContext());

        this.Labels.Add(0, generator.DefineLabel());
    }

    public Signature[]? FunctionSignatures;

    public MethodInfo[]? Methods;

    public Signature[]? Types;

    public GlobalInfo[]? Globals;

    public readonly Dictionary<uint, MethodInfo> DelegateInvokersByTypeIndex = [];

    // The methods that make an indirect call, by the type of the function called and the table it is looked up in.
    public readonly Dictionary<(uint Type, uint Table), MethodBuilder> DelegateRemappersByType = [];

    // The fields holding the tables, by table index: imported ones first, then those the module defines.
    public readonly List<FieldBuilder> Tables = [];

    // One entry per element segment, in order.  A passive segment has a field that holds its functions until it is
    // discarded; the others have none, because nothing can be copied from them once the instance exists.
    public readonly List<FieldBuilder?> ElementSegments = [];

    internal const MethodAttributes HelperMethodAttributes =
        MethodAttributes.Private |
        MethodAttributes.Static |
        MethodAttributes.HideBySig
        ;

    private readonly Dictionary<HelperMethod, MethodBuilder> helperMethods = [];

    public MethodInfo this[HelperMethod helper]
    {
        get
        {
            if (this.helperMethods.TryGetValue(helper, out var builder))
                return builder;

            throw new InvalidOperationException(); // Shouldn't be possible.
        }
    }

    public MethodInfo this[HelperMethod helper, Func<HelperMethod, CompilationContext, MethodBuilder> creator]
    {
        get
        {
            if (this.helperMethods.TryGetValue(helper, out var builder))
                return builder;

            this.helperMethods.Add(helper, builder = creator(helper, this));
            return builder;
        }
    }

    public Signature? Signature;

    // The fields holding the linear memories, by memory index: imported ones first, then those the module defines.
    public readonly List<FieldBuilder> Memories = [];

    // The number of data segments as the data count section declares it.  Code is compiled before the data section is
    // read, so this is all that is known about the segments when an instruction refers to one.
    public uint? DataCount;

    // The fields holding the bytes of the data segments that instructions refer to, by segment index.  The data section
    // fills those of passive segments when an instance is created; a dropped or active segment is null.
    public readonly Dictionary<uint, FieldBuilder> DataSegments = [];

    public WebAssemblyValueType[]? Locals;

    public readonly BlockStack Depth = new();

    public OpCode Previous;

    public readonly Dictionary<uint, Label> Labels = [];

    public readonly HashSet<Label> LoopLabels = [];

    public readonly Stack<WebAssemblyValueType> Stack = new();

    public readonly Dictionary<int, BlockContext> BlockContexts = [];

    // Locals that hold the value a branch carries while the values beneath it are discarded, one per type per function.
    private readonly Dictionary<WebAssemblyValueType, LocalBuilder> branchValueLocals = [];

    public WebAssemblyValueType[] CheckedLocals => Locals ?? throw new InvalidOperationException();

    public Signature[] CheckedFunctionSignatures => FunctionSignatures ?? throw new InvalidOperationException();

    public MethodInfo[] CheckedMethods => Methods ?? throw new InvalidOperationException();

    public Signature[] CheckedTypes => Types ?? throw new InvalidOperationException();

    public TypeBuilder CheckedExportsBuilder
    {
        get => this.ExportsBuilder ?? throw new InvalidOperationException();
        set
        {
            this.ExportsBuilder = value ?? throw new ArgumentNullException(nameof(value));
        }
    }

    private ILGenerator CheckedGenerator => this.generator ?? throw new InvalidOperationException();

    public Signature CheckedSignature => this.Signature ?? throw new InvalidOperationException();

    public Label DefineLabel() => CheckedGenerator.DefineLabel();

    public void MarkLabel(Label loc) => CheckedGenerator.MarkLabel(loc);

    public void EmitLoadThis() => CheckedGenerator.EmitLoadArg(CheckedSignature.ParameterTypes.Length);

    public void EmitLoadMemory(uint index)
    {
        if (index >= this.Memories.Count)
        {
            throw new CompilerException(this.Memories.Count == 0
                ? "Cannot use instructions that depend on linear memory when linear memory is not defined."
                : $"Memory index {index} is out of range, the module has {this.Memories.Count} linear memories.");
        }

        this.EmitLoadThis();
        this.Emit(OpCodes.Ldfld, this.Memories[(int)index]);
    }

    public FieldBuilder GetTable(uint index)
    {
        if (index >= this.Tables.Count)
        {
            throw new CompilerException(this.Tables.Count == 0
                ? "Cannot use instructions that depend on a table when no table is defined."
                : $"Table index {index} is out of range, the module has {this.Tables.Count} tables.");
        }

        return this.Tables[(int)index];
    }

    public void EmitLoadTable(uint index)
    {
        var table = this.GetTable(index);
        this.EmitLoadThis();
        this.Emit(OpCodes.Ldfld, table);
    }

    public FieldBuilder? GetElementSegment(uint index)
    {
        if (index >= this.ElementSegments.Count)
            throw new CompilerException($"Element segment index {index} is out of range, the module has {this.ElementSegments.Count} element segments.");

        return this.ElementSegments[(int)index];
    }

    public FieldBuilder GetDataSegment(uint index)
    {
        if (this.DataCount is not uint count)
            throw new CompilerException("Cannot use instructions that depend on a data segment when the data count section is not defined.");

        if (index >= count)
            throw new CompilerException($"Data segment index {index} is out of range, the module declares {count} data segments.");

        if (!this.DataSegments.TryGetValue(index, out var segment))
            this.DataSegments.Add(index, segment = this.CheckedExportsBuilder.DefineField($"☣ Data Segment {index}", typeof(byte[]), FieldAttributes.Private));

        return segment;
    }

    public void Emit(ILOpCode opcode) => CheckedGenerator.Emit(opcode);

    public void Emit(ILOpCode opcode, byte arg) => CheckedGenerator.Emit(opcode, arg);

    public void Emit(ILOpCode opcode, int arg) => CheckedGenerator.Emit(opcode, arg);

    public void Emit(ILOpCode opcode, long arg) => CheckedGenerator.Emit(opcode, arg);

    public void Emit(ILOpCode opcode, float arg) => CheckedGenerator.Emit(opcode, arg);

    public void Emit(ILOpCode opcode, double arg) => CheckedGenerator.Emit(opcode, arg);

    public void Emit(ILOpCode opcode, Label label) => CheckedGenerator.Emit(opcode, label);

    public void Emit(ILOpCode opcode, Label[] labels) => CheckedGenerator.Emit(opcode, labels);

    public void Emit(ILOpCode opcode, FieldInfo field) => CheckedGenerator.Emit(opcode, field);

    public void Emit(ILOpCode opcode, MethodInfo meth) => CheckedGenerator.Emit(opcode, meth);

    public void Emit(ILOpCode opcode, ConstructorInfo con) => CheckedGenerator.Emit(opcode, con);

    public void Emit(ILOpCode opcode, LocalBuilder local) => CheckedGenerator.Emit(opcode, local);

    public LocalBuilder DeclareLocal(Type localType) => CheckedGenerator.DeclareLocal(localType);

    public WebAssemblyValueType? PopStack(OpCode opcode, WebAssemblyValueType? expectedType)
    {
        return PopStack(opcode, [expectedType], 1).FirstOrDefault();
    }

    public void PopStackNoReturn(OpCode opcode)
    {
        var stackCount = this.Stack.Count;

        if (stackCount <= this.CurrentBlockContext.InitialStackSize)
        {
            if (this.IsUnreachable)
                return;

            throw new StackTooSmallException(opcode, 1, stackCount);
        }

        this.Stack.Pop();
    }

    public void PopStackNoReturn(OpCode opcode, WebAssemblyValueType expectedType)
    {
        var stackCount = this.Stack.Count;

        if (stackCount <= this.CurrentBlockContext.InitialStackSize)
        {
            if (this.IsUnreachable)
                return;

            throw new StackTooSmallException(opcode, 1, stackCount);
        }

        var type = this.Stack.Pop();
        if (type != expectedType)
            throw new StackTypeInvalidException(opcode, expectedType, type);
    }

    public void PopStackNoReturn(OpCode opcode, WebAssemblyValueType expectedType1, WebAssemblyValueType expectedType2)
    {
        var initialStackSize = this.Stack.Count;
        var blockContextInitialStackSize = this.CurrentBlockContext.InitialStackSize;

        var expected = expectedType1;
        if (initialStackSize <= blockContextInitialStackSize)
        {
            if (this.IsUnreachable)
                return;

            throw new StackTooSmallException(opcode, 2, initialStackSize);
        }

        var type = this.Stack.Pop();
        if (type != expected)
            throw new StackTypeInvalidException(opcode, expected, type);

        expected = expectedType2;
        if (initialStackSize - 1 <= blockContextInitialStackSize)
        {
            if (this.IsUnreachable)
                return;

            throw new StackTooSmallException(opcode, 2, initialStackSize);
        }

        type = this.Stack.Pop();
        if (type != expected)
            throw new StackTypeInvalidException(opcode, expected, type);
    }

    public void PopStackNoReturn(OpCode opcode, IEnumerable<WebAssemblyValueType?> expectedTypes, int expectedCount)
    {
        var initialStackSize = this.Stack.Count;
        var blockContextInitialStackSize = this.CurrentBlockContext.InitialStackSize;

        foreach (var expected in expectedTypes)
        {
            if (this.Stack.Count <= blockContextInitialStackSize)
            {
                if (this.IsUnreachable)
                    continue;

                throw new StackTooSmallException(opcode, expectedCount, initialStackSize);
            }

            var type = this.Stack.Pop();
            if (expected.HasValue && type != expected)
                throw new StackTypeInvalidException(opcode, expected.Value, type);
        }
    }

    /// <summary>
    /// Pop multiple types from stack and test whether they match with expected types.
    /// The algorithm is based on the validation algorithm described in WASM spec.
    /// See: https://webassembly.github.io/spec/core/appendix/algorithm.html
    /// </summary>
    /// <param name="opcode">OpCode of the instruction (for exception message).</param>
    /// <param name="expectedTypes">Sequence of expected types (or null, which indicates any type is accepted)</param>
    /// <param name="expectedCount">The number of expected types.</param>
    /// <returns>Sequence of actually popped types (or null, which indicates unknown type).</returns>
    public IEnumerable<WebAssemblyValueType?> PopStack(OpCode opcode, IEnumerable<WebAssemblyValueType?> expectedTypes, int expectedCount)
    {
        var actualTypes = new List<WebAssemblyValueType?>(expectedCount);
        var initialStackSize = this.Stack.Count;
        var blockContextInitialStackSize = this.CurrentBlockContext.InitialStackSize;

        foreach (var expected in expectedTypes)
        {
            WebAssemblyValueType? type;

            if (this.Stack.Count <= blockContextInitialStackSize)
            {
                if (this.IsUnreachable)
                    type = null;
                else
                    throw new StackTooSmallException(opcode, expectedCount, initialStackSize);
            }
            else
            {
                type = this.Stack.Pop();
            }

            if (type.HasValue)
            {
                if (expected.HasValue && type != expected)
                    throw new StackTypeInvalidException(opcode, expected.Value, type.Value);
            }
            else
            {
                type = expected;
            }

            actualTypes.Add(type);
        }

        return actualTypes;
    }

    public void ValidateStack(OpCode opcode, WebAssemblyValueType expectedType)
    {
        this.PopStackNoReturn(opcode, expectedType);
        this.Stack.Push(expectedType);
    }

    private BlockContext CurrentBlockContext => this.BlockContexts[this.Depth.Count];

    /// <summary>
    /// Hands out, once, the label that the condition of the current "if" jumps to when it is false.
    /// </summary>
    public Label? TakePendingElse()
    {
        var block = this.CurrentBlockContext;
        var label = block.PendingElse;
        block.PendingElse = null;
        return label;
    }

    /// <summary>
    /// The size of the stack when the current block was entered.
    /// </summary>
    public int CurrentBlockInitialStackSize => this.CurrentBlockContext.InitialStackSize;

    /// <summary>
    /// Counts the values that a branch to the label at the given relative depth leaves behind: everything pushed since
    /// the target was entered, other than the value the label takes.  WebAssembly discards them implicitly, but the CLR
    /// requires every path into a label to arrive with the same stack, so the branch has to pop them itself.
    /// </summary>
    public int GetBranchSurplus(uint relativeDepth, bool carriesValue)
    {
        // Nothing in an unreachable stretch executes, and the tracked stack no longer mirrors the real one there.
        if (this.IsUnreachable)
            return 0;

        var target = this.BlockContexts[this.Depth.Count - checked((int)relativeDepth)];
        return this.Stack.Count - target.InitialStackSize - (carriesValue ? 1 : 0);
    }

    /// <summary>
    /// Emits the pops for <see cref="GetBranchSurplus"/>, keeping the carried value (if any) on top.
    /// </summary>
    public void EmitBranchUnwind(int surplus, WebAssemblyValueType? carried)
    {
        if (surplus <= 0)
            return;

        LocalBuilder? value = null;
        if (carried.HasValue)
        {
            if (!this.branchValueLocals.TryGetValue(carried.Value, out value))
                this.branchValueLocals.Add(carried.Value, value = this.DeclareLocal(carried.Value.ToSystemType()));

            this.Emit(OpCodes.Stloc, value);
        }

        for (var i = 0; i < surplus; i++)
            this.Emit(OpCodes.Pop);

        if (value != null)
            this.Emit(OpCodes.Ldloc, value);
    }

    /// <summary>
    /// Marks the subsequent instructions as unreachable.
    /// </summary>
    public void MarkUnreachable()
    {
        var blockContext = this.CurrentBlockContext;
        blockContext.MarkUnreachable();

        //Revert the stack state into beginning of the current block
        //This is based on the validation algorithm defined in WASM spec.
        //See: https://webassembly.github.io/spec/core/appendix/algorithm.html
        while (this.Stack.Count > blockContext.InitialStackSize)
        {
            this.Stack.Pop();
        }
    }

    public void MarkReachable()
    {
        this.CurrentBlockContext.MarkReachable();
    }

    public bool IsUnreachable => this.CurrentBlockContext.IsUnreachable;
}
