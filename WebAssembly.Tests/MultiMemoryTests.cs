using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using WebAssembly.Instructions;
using WebAssembly.Runtime;

namespace WebAssembly;

/// <summary>
/// Tests modules that have more than one linear memory.  The specification test for it only checks that such a module
/// loads, so these cover what the instructions do with the memory they address and how the memory index is encoded.
/// </summary>
[TestClass]
public class MultiMemoryTests
{
    private static void AddFunction(Module module, string name, WebAssemblyValueType[] parameters, WebAssemblyValueType[] returns, params Instruction[] code)
    {
        module.Types.Add(new WebAssemblyType { Parameters = parameters, Returns = returns });
        module.Functions.Add(new Function((uint)module.Types.Count - 1));
        module.Exports.Add(new Export(name, (uint)module.Functions.Count - 1));
        module.Codes.Add(new FunctionBody(code));
    }

    private static Module WithBody(params Instruction[] code)
    {
        var module = new Module();
        module.Types.Add(new WebAssemblyType());
        module.Functions.Add(new Function());
        module.Codes.Add(new FunctionBody(code));
        return module;
    }

    private static byte[] ToBinary(Module module)
    {
        using var memory = new MemoryStream();
        module.WriteToBinary(memory);
        return memory.ToArray();
    }

    private static byte[] ReadBytes(UnmanagedMemory memory, int offset, int length)
    {
        var result = new byte[length];
        Marshal.Copy(memory.Start + offset, result, 0, length);
        return result;
    }

    /// <summary>
    /// The exports of a module that only exposes its two memories.
    /// </summary>
    public abstract class MemoryExports
    {
        /// <summary>
        /// The memory of index 0.
        /// </summary>
        public abstract UnmanagedMemory First { get; }

        /// <summary>
        /// The memory of index 1.
        /// </summary>
        public abstract UnmanagedMemory Second { get; }
    }

    private static void ExportMemories(Module module)
    {
        module.Exports.Add(new Export(nameof(MemoryExports.First), 0, ExternalKind.Memory));
        module.Exports.Add(new Export(nameof(MemoryExports.Second), 1, ExternalKind.Memory));
    }

    /// <summary>
    /// The exports of <see cref="MultiMemory_LoadAndStore_UseAddressedMemory"/>.
    /// </summary>
    public abstract class LoadStoreExports : MemoryExports
    {
        /// <summary>
        /// Writes to the second memory, 4 bytes past <paramref name="address"/>.
        /// </summary>
        public abstract void Store(int address, int value);

        /// <summary>
        /// Reads from the second memory, 4 bytes past <paramref name="address"/>.
        /// </summary>
        public abstract int Load(int address);

        /// <summary>
        /// Reads from the first memory.
        /// </summary>
        public abstract int LoadFirst(int address);
    }

    /// <summary>
    /// Ensures that loads and stores reach the memory they name and are range checked against its size.
    /// </summary>
    [TestMethod]
    public void MultiMemory_LoadAndStore_UseAddressedMemory()
    {
        var module = new Module();
        module.Memories.Add(new Memory(1, 1));
        module.Memories.Add(new Memory(2, 2));
        ExportMemories(module);
        AddFunction(module, nameof(LoadStoreExports.Store), [WebAssemblyValueType.Int32, WebAssemblyValueType.Int32], [],
            new LocalGet(0),
            new LocalGet(1),
            new Int32Store { MemoryIndex = 1, Offset = 4 },
            new End());
        AddFunction(module, nameof(LoadStoreExports.Load), [WebAssemblyValueType.Int32], [WebAssemblyValueType.Int32],
            new LocalGet(0),
            new Int32Load { MemoryIndex = 1, Offset = 4 },
            new End());
        AddFunction(module, nameof(LoadStoreExports.LoadFirst), [WebAssemblyValueType.Int32], [WebAssemblyValueType.Int32],
            new LocalGet(0),
            new Int32Load(),
            new End());

        using var compiled = module.ToInstance<LoadStoreExports>();
        var exports = compiled.Exports;
        var first = exports.First;
        var second = exports.Second;

        Assert.AreNotSame(first, second);
        Assert.AreEqual(1u, first.Current);
        Assert.AreEqual(2u, second.Current);

        exports.Store(8, 0x12345678);
        Assert.AreEqual(0x12345678, exports.Load(8));
        Assert.AreEqual(0x12345678, Marshal.ReadInt32(second.Start, 12));
        Assert.AreEqual(0, exports.LoadFirst(12));
        Assert.IsTrue(ReadBytes(first, 0, 32).All(b => b == 0), "The store reached the first memory.");

        // The second memory is a page larger than the first, so the same address is valid in one and not in the other.
        const int pageSize = (int)Memory.PageSize;
        exports.Store(pageSize, 7);
        Assert.AreEqual(7, exports.Load(pageSize));
        Assert.AreEqual(7, Marshal.ReadInt32(second.Start, pageSize + 4));

        var x = Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.LoadFirst(pageSize));
        Assert.AreEqual(Memory.PageSize, x.Offset);
        Assert.AreEqual(4u, x.Length);

        exports.Store(pageSize * 2 - 8, 9);
        Assert.AreEqual(9, exports.Load(pageSize * 2 - 8));

        x = Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Store(pageSize * 2 - 7, 0));
        Assert.AreEqual(Memory.PageSize * 2 - 3, x.Offset);
        Assert.AreEqual(4u, x.Length);

        x = Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Load(pageSize * 2 - 7));
        Assert.AreEqual(Memory.PageSize * 2 - 3, x.Offset);
        Assert.AreEqual(4u, x.Length);
    }

    /// <summary>
    /// The exports of <see cref="MultiMemory_VectorLoadAndStore_UseAddressedMemory"/>.
    /// </summary>
    public abstract class VectorExports : MemoryExports
    {
        /// <summary>
        /// Copies 16 bytes within the second memory, as a whole vector.
        /// </summary>
        public abstract void Copy(int from, int to);

        /// <summary>
        /// Copies 4 bytes within the second memory, through a lane of a vector.
        /// </summary>
        public abstract void CopyLane(int from, int to);
    }

    /// <summary>
    /// Ensures that the SIMD loads and stores, which have their own base classes, reach the memory they name.
    /// </summary>
    [TestMethod]
    public void MultiMemory_VectorLoadAndStore_UseAddressedMemory()
    {
        var module = new Module();
        module.Memories.Add(new Memory(1, 1));
        module.Memories.Add(new Memory(2, 2));
        ExportMemories(module);
        AddFunction(module, nameof(VectorExports.Copy), [WebAssemblyValueType.Int32, WebAssemblyValueType.Int32], [],
            new LocalGet(1),
            new LocalGet(0),
            new Vec128Load { MemoryIndex = 1 },
            new Vec128Store { MemoryIndex = 1 },
            new End());
        AddFunction(module, nameof(VectorExports.CopyLane), [WebAssemblyValueType.Int32, WebAssemblyValueType.Int32], [],
            new LocalGet(1),
            new LocalGet(0),
            new Vec128Const(),
            new Vec128Load32Lane { MemoryIndex = 1, LaneIndex = 2 },
            new Vec128Store32Lane { MemoryIndex = 1, LaneIndex = 2 },
            new End());

        using var compiled = module.ToInstance<VectorExports>();
        var exports = compiled.Exports;
        var first = exports.First;
        var second = exports.Second;

        var pattern = Enumerable.Range(1, 16).Select(value => (byte)(value * 3)).ToArray();
        Marshal.Copy(pattern, 0, second.Start + 32, pattern.Length);

        exports.Copy(32, 64);
        CollectionAssert.AreEqual(pattern, ReadBytes(second, 64, 16));

        exports.CopyLane(32, 96);
        CollectionAssert.AreEqual(pattern[..4], ReadBytes(second, 96, 4));
        CollectionAssert.AreEqual(new byte[4], ReadBytes(second, 100, 4));

        Assert.IsTrue(ReadBytes(first, 0, 128).All(b => b == 0), "A store reached the first memory.");

        // Beyond the first memory, within the second.
        const int pageSize = (int)Memory.PageSize;
        exports.Copy(32, pageSize * 2 - 16);
        CollectionAssert.AreEqual(pattern, ReadBytes(second, pageSize * 2 - 16, 16));
        exports.CopyLane(pageSize * 2 - 16, pageSize + 8);
        CollectionAssert.AreEqual(pattern[..4], ReadBytes(second, pageSize + 8, 4));

        var x = Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Copy(pageSize * 2 - 15, 0));
        Assert.AreEqual(Memory.PageSize * 2 - 15, x.Offset);
        Assert.AreEqual(16u, x.Length);

        x = Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.CopyLane(0, pageSize * 2 - 3));
        Assert.AreEqual(Memory.PageSize * 2 - 3, x.Offset);
        Assert.AreEqual(4u, x.Length);
    }

    /// <summary>
    /// The exports of <see cref="MultiMemory_SizeAndGrow_UseAddressedMemory"/>.
    /// </summary>
    public abstract class SizeGrowExports : MemoryExports
    {
        /// <summary>
        /// The size of the second memory.
        /// </summary>
        public abstract int Size();

        /// <summary>
        /// The size of the first memory.
        /// </summary>
        public abstract int SizeFirst();

        /// <summary>
        /// Grows the second memory.
        /// </summary>
        public abstract int Grow(int delta);
    }

    /// <summary>
    /// Ensures that <see cref="MemorySize"/> and <see cref="MemoryGrow"/> act on the memory they name.
    /// </summary>
    [TestMethod]
    public void MultiMemory_SizeAndGrow_UseAddressedMemory()
    {
        var module = new Module();
        module.Memories.Add(new Memory(1, 1));
        module.Memories.Add(new Memory(2, 4));
        ExportMemories(module);
        AddFunction(module, nameof(SizeGrowExports.Size), [], [WebAssemblyValueType.Int32],
            new MemorySize { MemoryIndex = 1 },
            new End());
        AddFunction(module, nameof(SizeGrowExports.SizeFirst), [], [WebAssemblyValueType.Int32],
            new MemorySize(),
            new End());
        AddFunction(module, nameof(SizeGrowExports.Grow), [WebAssemblyValueType.Int32], [WebAssemblyValueType.Int32],
            new LocalGet(0),
            new MemoryGrow { MemoryIndex = 1 },
            new End());

        using var compiled = module.ToInstance<SizeGrowExports>();
        var exports = compiled.Exports;

        Assert.AreEqual(2, exports.Size());
        Assert.AreEqual(1, exports.SizeFirst());

        Assert.AreEqual(2, exports.Grow(1));
        Assert.AreEqual(3, exports.Size());
        Assert.AreEqual(3u, exports.Second.Current);
        Assert.AreEqual(1, exports.SizeFirst());
        Assert.AreEqual(1u, exports.First.Current);

        // The maximum of the second memory applies, not that of the first, which is already full.
        Assert.AreEqual(-1, exports.Grow(2));
        Assert.AreEqual(3, exports.Grow(1));
        Assert.AreEqual(4, exports.Size());
        Assert.AreEqual(-1, exports.Grow(1));
        Assert.AreEqual(1, exports.SizeFirst());
    }

    /// <summary>
    /// Ensures that a data segment is copied to the memory it names, and range checked against it.
    /// </summary>
    [TestMethod]
    public void MultiMemory_Data_InitializesAddressedMemory()
    {
        const int pageSize = (int)Memory.PageSize;

        var module = new Module();
        module.Memories.Add(new Memory(1, 1));
        module.Memories.Add(new Memory(2, 2));
        ExportMemories(module);
        module.Data.Add(new Data
        {
            InitializerExpression = [new Int32Constant(4), new End()],
            RawData = [1, 2, 3, 4],
        });
        module.Data.Add(new Data
        {
            Index = 1,
            InitializerExpression = [new Int32Constant(pageSize + 4), new End()], // Beyond the first memory.
            RawData = [5, 6, 7, 8],
        });

        var read = module.BinaryRoundTrip().Data;
        Assert.AreEqual(2, read.Count);
        Assert.AreEqual(0u, read[0].Index);
        Assert.AreEqual(1u, read[1].Index);
        CollectionAssert.AreEqual(new byte[] { 5, 6, 7, 8 }, read[1].RawData.ToArray());
        Assert.AreEqual(new Int32Constant(pageSize + 4), read[1].InitializerExpression[0]);

        using var compiled = module.ToInstance<MemoryExports>();
        var exports = compiled.Exports;

        CollectionAssert.AreEqual(new byte[] { 0, 0, 0, 0, 1, 2, 3, 4, 0, 0, 0, 0 }, ReadBytes(exports.First, 0, 12));
        CollectionAssert.AreEqual(new byte[12], ReadBytes(exports.Second, 0, 12));
        CollectionAssert.AreEqual(new byte[] { 0, 0, 0, 0, 5, 6, 7, 8, 0, 0, 0, 0 }, ReadBytes(exports.Second, pageSize, 12));
    }

    /// <summary>
    /// Ensures that a data segment for the first memory keeps its original encoding, and that one for another memory uses
    /// the form that carries a memory index.
    /// </summary>
    [TestMethod]
    public void MultiMemory_Data_Encoding()
    {
        static byte[] Segment(uint index)
        {
            var module = new Module();
            module.Data.Add(new Data
            {
                Index = index,
                InitializerExpression = [new Int32Constant(4), new End()],
                RawData = [9],
            });
            return ToBinary(module);
        }

        // Section: [id, size, count], then [kind, (memory index), i32.const, 4, end, length, byte].
        CollectionAssert.AreEqual(new byte[] { 0x0b, 0x07, 0x01, 0x00, 0x41, 0x04, 0x0b, 0x01, 0x09 }, Segment(0)[^9..]);
        CollectionAssert.AreEqual(new byte[] { 0x0b, 0x08, 0x01, 0x02, 0x01, 0x41, 0x04, 0x0b, 0x01, 0x09 }, Segment(1)[^10..]);
        CollectionAssert.AreEqual(new byte[] { 0x0b, 0x09, 0x01, 0x02, 0xac, 0x02, 0x41, 0x04, 0x0b, 0x01, 0x09 }, Segment(300)[^11..]);
    }

    /// <summary>
    /// The exports of <see cref="MultiMemory_ImportedMemoriesPrecedeDefinedOnes"/>.
    /// </summary>
    public abstract class ImportExports
    {
        /// <summary>
        /// Writes to the memory of index 0.
        /// </summary>
        public abstract void StoreImported(int address, int value);

        /// <summary>
        /// Writes to the memory of index 1.
        /// </summary>
        public abstract void StoreDefined(int address, int value);

        /// <summary>
        /// The memory of index 0.
        /// </summary>
        public abstract UnmanagedMemory Imported { get; }

        /// <summary>
        /// The memory of index 1.
        /// </summary>
        public abstract UnmanagedMemory Defined { get; }
    }

    /// <summary>
    /// Ensures that an imported memory and a defined one can coexist, the import taking the lower index.
    /// </summary>
    [TestMethod]
    public void MultiMemory_ImportedMemoriesPrecedeDefinedOnes()
    {
        var module = new Module();
        module.Imports.Add(new Import.Memory("Test", "Memory", new Memory(1, 1)));
        module.Memories.Add(new Memory(1, 1));
        module.Exports.Add(new Export(nameof(ImportExports.Imported), 0, ExternalKind.Memory));
        module.Exports.Add(new Export(nameof(ImportExports.Defined), 1, ExternalKind.Memory));
        AddFunction(module, nameof(ImportExports.StoreImported), [WebAssemblyValueType.Int32, WebAssemblyValueType.Int32], [],
            new LocalGet(0),
            new LocalGet(1),
            new Int32Store(),
            new End());
        AddFunction(module, nameof(ImportExports.StoreDefined), [WebAssemblyValueType.Int32, WebAssemblyValueType.Int32], [],
            new LocalGet(0),
            new LocalGet(1),
            new Int32Store { MemoryIndex = 1 },
            new End());

        using var imported = new UnmanagedMemory(1, 1);
        UnmanagedMemory defined;
        using (var compiled = module.ToInstance<ImportExports>(new ImportDictionary
            {
                { "Test", "Memory", new MemoryImport(() => imported) },
            }))
        {
            var exports = compiled.Exports;
            defined = exports.Defined;

            Assert.AreSame(imported, exports.Imported);
            Assert.AreNotSame(imported, defined);

            exports.StoreImported(16, 11);
            exports.StoreDefined(16, 22);
            Assert.AreEqual(11, Marshal.ReadInt32(imported.Start, 16));
            Assert.AreEqual(22, Marshal.ReadInt32(defined.Start, 16));
        }

        // The instance owns the memory it defined, and only that one.
        Assert.AreEqual(IntPtr.Zero, defined.Start);
        Assert.AreNotEqual(IntPtr.Zero, imported.Start);
        Assert.AreEqual(11, Marshal.ReadInt32(imported.Start, 16));
    }

    /// <summary>
    /// Ensures that every memory a module defines is released with the instance.
    /// </summary>
    [TestMethod]
    public void MultiMemory_Dispose_ReleasesEveryDefinedMemory()
    {
        var module = new Module();
        module.Memories.Add(new Memory(1, 1));
        module.Memories.Add(new Memory(1, 1));
        ExportMemories(module);

        var compiled = module.ToInstance<MemoryExports>();
        var first = compiled.Exports.First;
        var second = compiled.Exports.Second;
        Assert.AreNotEqual(IntPtr.Zero, first.Start);
        Assert.AreNotEqual(IntPtr.Zero, second.Start);

        compiled.Dispose();

        Assert.AreEqual(IntPtr.Zero, first.Start);
        Assert.AreEqual(IntPtr.Zero, second.Start);
    }

    /// <summary>
    /// Ensures that references to memories that do not exist are rejected.
    /// </summary>
    [TestMethod]
    public void MultiMemory_UndefinedMemoryIndex_IsRejected()
    {
        static Module TwoMemories()
        {
            var module = new Module();
            module.Memories.Add(new Memory(1, 1));
            module.Memories.Add(new Memory(1, 1));
            return module;
        }

        Instruction[][] bodies =
        [
            [new Int32Constant(0), new Int32Load { MemoryIndex = 2 }, new Drop(), new End()],
            [new Int32Constant(0), new Int32Constant(0), new Int32Store { MemoryIndex = 2 }, new End()],
            [new Int32Constant(0), new Vec128Load { MemoryIndex = 2 }, new Drop(), new End()],
            [new Int32Constant(0), new Vec128Const(), new Vec128Store { MemoryIndex = 2 }, new End()],
            [new Int32Constant(0), new Vec128Const(), new Vec128Load8Lane { MemoryIndex = 2 }, new Drop(), new End()],
            [new Int32Constant(0), new Vec128Const(), new Vec128Store8Lane { MemoryIndex = 2 }, new End()],
            [new MemorySize { MemoryIndex = 2 }, new Drop(), new End()],
            [new Int32Constant(0), new MemoryGrow { MemoryIndex = 2 }, new Drop(), new End()],
        ];

        foreach (var body in bodies)
        {
            var module = TwoMemories();
            AddFunction(module, "Test", [], [], body);
            var x = Assert.ThrowsException<CompilerException>(() => module.ToInstance<object>(), string.Join(" ", body.Select(instruction => instruction.ToString())));
            StringAssert.Contains(x.Message, "Memory index 2 is out of range");
        }

        {
            var module = TwoMemories();
            module.Exports.Add(new Export("Third", 2, ExternalKind.Memory));
            Assert.ThrowsException<ModuleLoadException>(() => module.ToInstance<object>());
        }

        {
            var module = TwoMemories();
            module.Data.Add(new Data
            {
                Index = 2,
                InitializerExpression = [new Int32Constant(0), new End()],
                RawData = [1],
            });
            Assert.ThrowsException<ModuleLoadException>(() => module.ToInstance<object>());
        }
    }

    /// <summary>
    /// Ensures that memory instructions with a memory index are read back as written.
    /// </summary>
    [TestMethod]
    public void MultiMemory_Instruction_BinaryRoundTrip()
    {
        // 300 takes two bytes as LEB128, so it tells a variable-length index from a single byte.
        Instruction[] written =
        [
            new Int32Load { MemoryIndex = 1, Flags = MemoryImmediateInstruction.Options.Align4, Offset = 0x1234 },
            new Int64Load8Signed { MemoryIndex = 300 },
            new Float64Store { MemoryIndex = 1, Flags = MemoryImmediateInstruction.Options.Align8, Offset = 5 },
            new Int32Store16 { MemoryIndex = 300, Flags = MemoryImmediateInstruction.Options.Align2 },
            new Int32Load { Flags = MemoryImmediateInstruction.Options.Align4, Offset = 0x1234 },
            new MemorySize { MemoryIndex = 1 },
            new MemorySize { MemoryIndex = 300 },
            new MemoryGrow { MemoryIndex = 1 },
            new MemoryGrow { MemoryIndex = 300 },
            new MemoryGrow(),
            new Vec128Load { MemoryIndex = 1, Flags = MemoryImmediateInstruction.Options.Align16, Offset = 0x1234 },
            new Vec128Store { MemoryIndex = 300, Offset = 7 },
            new Vec128Load32Zero { MemoryIndex = 1 },
            new Vec128Load { Offset = 0x1234 },
            new Vec128Load16Lane { MemoryIndex = 1, Flags = MemoryImmediateInstruction.Options.Align2, Offset = 0x1234, LaneIndex = 5 },
            new Vec128Store64Lane { MemoryIndex = 300, LaneIndex = 1 },
            new Vec128Store64Lane { LaneIndex = 1 },
            new End(),
        ];

        var read = WithBody(written).BinaryRoundTrip().Codes[0].Code;

        Assert.AreEqual(
            string.Join(" ", written.Select(instruction => instruction.ToString())),
            string.Join(" ", read.Select(instruction => instruction.ToString())));
        Assert.IsTrue(written.SequenceEqual(read), "Instructions do not equal the ones written.");

        var load = (Int32Load)read[0];
        Assert.AreEqual(1u, load.MemoryIndex);
        Assert.AreEqual(MemoryImmediateInstruction.Options.Align4, load.Flags);
        Assert.AreEqual(0x1234u, load.Offset);
        Assert.AreEqual(300u, ((Int64Load8Signed)read[1]).MemoryIndex);
        Assert.AreEqual(0u, ((Int32Load)read[4]).MemoryIndex);
        Assert.AreEqual(300u, ((MemorySize)read[6]).MemoryIndex);
        Assert.AreEqual(300u, ((MemoryGrow)read[8]).MemoryIndex);

        var vectorLoad = (Vec128Load)read[10];
        Assert.AreEqual(1u, vectorLoad.MemoryIndex);
        Assert.AreEqual(MemoryImmediateInstruction.Options.Align16, vectorLoad.Flags);
        Assert.AreEqual(0x1234u, vectorLoad.Offset);

        var lane = (Vec128Load16Lane)read[14];
        Assert.AreEqual(1u, lane.MemoryIndex);
        Assert.AreEqual(MemoryImmediateInstruction.Options.Align2, lane.Flags);
        Assert.AreEqual(0x1234u, lane.Offset);
        Assert.AreEqual(5, lane.LaneIndex);
        Assert.AreEqual(300u, ((Vec128Store64Lane)read[15]).MemoryIndex);
    }

    /// <summary>
    /// Ensures that the memory index takes the encoding of the specification, and that instructions for the first memory
    /// are written as they were before memory indexes existed.
    /// </summary>
    [TestMethod]
    public void MultiMemory_Instruction_Encoding()
    {
        static byte[] Body(Instruction instruction) => ToBinary(WithBody(instruction, new End()));

        // Body: [size, local count, opcode, immediates, end].  0x40 in the alignment announces the memory index after it.
        CollectionAssert.AreEqual(
            new byte[] { 0x05, 0x00, 0x28, 0x02, 0x10, 0x0b },
            Body(new Int32Load { Flags = MemoryImmediateInstruction.Options.Align4, Offset = 0x10 })[^6..]);
        CollectionAssert.AreEqual(
            new byte[] { 0x06, 0x00, 0x28, 0x42, 0x01, 0x10, 0x0b },
            Body(new Int32Load { MemoryIndex = 1, Flags = MemoryImmediateInstruction.Options.Align4, Offset = 0x10 })[^7..]);
        CollectionAssert.AreEqual(
            new byte[] { 0x07, 0x00, 0x36, 0x40, 0xac, 0x02, 0x10, 0x0b },
            Body(new Int32Store { MemoryIndex = 300, Offset = 0x10 })[^8..]);

        CollectionAssert.AreEqual(new byte[] { 0x04, 0x00, 0x3f, 0x00, 0x0b }, Body(new MemorySize())[^5..]);
        CollectionAssert.AreEqual(new byte[] { 0x04, 0x00, 0x3f, 0x01, 0x0b }, Body(new MemorySize { MemoryIndex = 1 })[^5..]);
        CollectionAssert.AreEqual(new byte[] { 0x04, 0x00, 0x40, 0x00, 0x0b }, Body(new MemoryGrow())[^5..]);
        CollectionAssert.AreEqual(new byte[] { 0x05, 0x00, 0x40, 0xac, 0x02, 0x0b }, Body(new MemoryGrow { MemoryIndex = 300 })[^6..]);

        CollectionAssert.AreEqual(
            new byte[] { 0x06, 0x00, 0xfd, 0x00, 0x04, 0x10, 0x0b },
            Body(new Vec128Load { Flags = MemoryImmediateInstruction.Options.Align16, Offset = 0x10 })[^7..]);
        CollectionAssert.AreEqual(
            new byte[] { 0x07, 0x00, 0xfd, 0x00, 0x44, 0x01, 0x10, 0x0b },
            Body(new Vec128Load { MemoryIndex = 1, Flags = MemoryImmediateInstruction.Options.Align16, Offset = 0x10 })[^8..]);

        // The same bytes that the specification test for multiple memories has for "v128.store8_lane 1 offset=0 1".
        CollectionAssert.AreEqual(
            new byte[] { 0x07, 0x00, 0xfd, 0x58, 0x00, 0x00, 0x01, 0x0b },
            Body(new Vec128Store8Lane { LaneIndex = 1 })[^8..]);
        CollectionAssert.AreEqual(
            new byte[] { 0x08, 0x00, 0xfd, 0x58, 0x40, 0x01, 0x00, 0x01, 0x0b },
            Body(new Vec128Store8Lane { MemoryIndex = 1, LaneIndex = 1 })[^9..]);
    }

    /// <summary>
    /// Ensures that a memory index of 0 that is written out, which is valid though not what any writer needs to produce,
    /// is read as the first memory and not as part of the alignment.
    /// </summary>
    [TestMethod]
    public void MultiMemory_Instruction_ExplicitFirstMemory()
    {
        byte[] binary =
        [
            0x00, 0x61, 0x73, 0x6d, 0x01, 0x00, 0x00, 0x00,
            0x01, 0x05, 0x01, 0x60, 0x00, 0x01, 0x7f, // Type: () -> i32
            0x03, 0x02, 0x01, 0x00, // Function 0 has type 0
            0x05, 0x05, 0x02, 0x00, 0x01, 0x00, 0x01, // Two memories of one page
            0x07, 0x0c, 0x02, // Exports:
            0x04, 0x54, 0x65, 0x73, 0x74, 0x00, 0x00, // function 0 as "Test"
            0x01, 0x4d, 0x02, 0x00, // memory 0 as "M"
            0x0a, 0x0a, 0x01, 0x08, 0x00, // One function body without locals
            0x41, 0x08, // i32.const 8
            0x28, 0x42, 0x00, 0x10, // i32.load: alignment 2 with a memory index announced, memory 0, offset 16
            0x0b, // end
        ];

        Module module;
        using (var stream = new MemoryStream(binary))
            module = Module.ReadFromBinary(stream);

        var load = module.Codes[0].Code.OfType<Int32Load>().Single();
        Assert.AreEqual(0u, load.MemoryIndex);
        Assert.AreEqual(MemoryImmediateInstruction.Options.Align4, load.Flags);
        Assert.AreEqual(0x10u, load.Offset);
        Assert.AreEqual(new Int32Load { Flags = MemoryImmediateInstruction.Options.Align4, Offset = 0x10 }, load);

        using (var stream = new MemoryStream(binary))
        {
            using var compiled = Compile.FromBinary<dynamic>(stream)(new ImportDictionary());
            var memory = (UnmanagedMemory)compiled.Exports.M;
            Marshal.WriteInt32(memory.Start, 24, 77);
            Assert.AreEqual<int>(77, compiled.Exports.Test());
        }
    }

    /// <summary>
    /// Ensures that the memory index takes part in the equality of instructions.
    /// </summary>
    [TestMethod]
    public void MultiMemory_Instruction_EqualityIncludesMemoryIndex()
    {
        static void Check<T>(Func<uint, T> create)
            where T : Instruction
        {
            Assert.AreEqual(create(0), create(0));
            Assert.AreEqual(create(1), create(1));
            Assert.AreEqual(create(1).GetHashCode(), create(1).GetHashCode());
            Assert.AreNotEqual(create(0), create(1));
            Assert.AreNotEqual(create(1), create(2));
        }

        Check(index => new Int32Load { MemoryIndex = index });
        Check(index => new Int64Store { MemoryIndex = index });
        Check(index => new MemorySize { MemoryIndex = index });
        Check(index => new MemoryGrow { MemoryIndex = index });
        Check(index => new Vec128Load { MemoryIndex = index });
        Check(index => new Vec128Store { MemoryIndex = index });
        Check(index => new Vec128Load8Lane { MemoryIndex = index });
        Check(index => new Vec128Store8Lane { MemoryIndex = index });
    }

    /// <summary>
    /// Ensures that the property that <see cref="MemorySize"/> and <see cref="MemoryGrow"/> had for their immediate before
    /// it became the memory index still reflects it.
    /// </summary>
    [TestMethod]
    public void MultiMemory_Reserved_MirrorsMemoryIndex()
    {
        Assert.AreEqual(0, new MemorySize().Reserved);
        Assert.AreEqual(1, new MemorySize { MemoryIndex = 1 }.Reserved);
        Assert.AreEqual(1u, new MemorySize { Reserved = 1 }.MemoryIndex);

        Assert.AreEqual(0, new MemoryGrow().Reserved);
        Assert.AreEqual(1, new MemoryGrow { MemoryIndex = 1 }.Reserved);
        Assert.AreEqual(1u, new MemoryGrow { Reserved = 1 }.MemoryIndex);
    }
}
