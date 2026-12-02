using Microsoft.VisualStudio.TestTools.UnitTesting;
using WebAssembly.Runtime;
using static WebAssembly.Instructions.BulkMemoryTestHelper;

namespace WebAssembly.Instructions;

/// <summary>
/// Tests the <see cref="DataDrop"/> instruction.
/// </summary>
[TestClass]
public class DataDropTests
{
    /// <summary>
    /// The exports of <see cref="DataDrop_Compiled"/>, whose <see cref="BulkMemoryExports.Test"/> copies from the segment to the second memory.
    /// </summary>
    public abstract class DropExports : BulkMemoryExports
    {
        /// <summary>
        /// Discards the segment.
        /// </summary>
        public abstract void Drop();
    }

    /// <summary>
    /// The exports of <see cref="DataDrop_WithoutMemory"/>.
    /// </summary>
    public abstract class DropOnlyExports
    {
        /// <summary>
        /// Discards the segment.
        /// </summary>
        public abstract void Drop();
    }

    /// <summary>
    /// Ensures that the instruction is written in the encoding of the specification and read back as written.
    /// </summary>
    [TestMethod]
    public void DataDrop_BinaryRoundTrip()
    {
        // Body: [size, local count, 0xfc, opcode, data index, end].  300 takes two bytes as LEB128.
        CollectionAssert.AreEqual(new byte[] { 0x05, 0x00, 0xfc, 0x09, 0x00, 0x0b }, Body(new DataDrop(), new End())[^6..]);
        CollectionAssert.AreEqual(new byte[] { 0x06, 0x00, 0xfc, 0x09, 0xac, 0x02, 0x0b }, Body(new DataDrop { DataIndex = 300 }, new End())[^7..]);

        var written = new DataDrop { DataIndex = 300 };
        var read = WithBody(written, new End()).BinaryRoundTrip().Codes[0].Code[0];

        Assert.IsInstanceOfType<DataDrop>(read);
        Assert.AreEqual(300u, ((DataDrop)read).DataIndex);
        Assert.AreEqual(written, read);
        Assert.AreEqual(written.GetHashCode(), read.GetHashCode());
        Assert.AreEqual("data.drop", read.ToString());
    }

    /// <summary>
    /// Ensures that the data index takes part in the equality of the instruction.
    /// </summary>
    [TestMethod]
    public void DataDrop_Equals()
    {
        TestUtility.AreEqual<Instruction>(new DataDrop(), new DataDrop());
        TestUtility.AreEqual<Instruction>(new DataDrop { DataIndex = 1 }, new DataDrop { DataIndex = 1 });
        TestUtility.AreNotEqual<Instruction>(new DataDrop(), new DataDrop { DataIndex = 1 });
        TestUtility.AreNotEqual<Instruction>(new DataDrop(), new MemoryFill());
    }

    /// <summary>
    /// Tests compilation and execution of the <see cref="DataDrop"/> instruction.
    /// </summary>
    [TestMethod]
    public void DataDrop_Compiled()
    {
        var module = new Module { DataCount = 2 };
        module.Memories.Add(new Memory(1, 1));
        module.Memories.Add(new Memory(1, 1));
        module.Exports.Add(new Export(nameof(DropExports.First), 0, ExternalKind.Memory));
        module.Exports.Add(new Export(nameof(DropExports.Second), 1, ExternalKind.Memory));
        module.Data.Add(new Data { IsPassive = true, RawData = [7] });
        module.Data.Add(new Data { IsPassive = true, RawData = [1, 2, 3] });
        module.AddFunction(nameof(DropExports.Test), new MemoryInit { DataIndex = 1, MemoryIndex = 1 });
        module.AddFunction(nameof(DropExports.Drop), [], new DataDrop { DataIndex = 1 }, new End());

        // Every instance has segments of its own.
        var create = module.Compile<DropExports>();
        using var compiled = create(new ImportDictionary());
        using var untouched = create(new ImportDictionary());
        var exports = compiled.Exports;

        exports.Test(0, 0, 3);
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, ReadBytes(exports.Second, 0, 3));

        exports.Drop();

        // What is left of the segment is an empty range at its start.
        exports.Test(8, 0, 0);
        Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Test(8, 0, 1));
        Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Test(8, 1, 0));
        CollectionAssert.AreEqual(new byte[3], ReadBytes(exports.Second, 8, 3));

        // Dropping it again changes nothing.
        exports.Drop();
        exports.Test(8, 0, 0);
        Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Test(8, 0, 1));

        untouched.Exports.Test(8, 1, 2);
        CollectionAssert.AreEqual(new byte[] { 2, 3 }, ReadBytes(untouched.Exports.Second, 8, 2));
    }

    /// <summary>
    /// Ensures that a module can have and drop a passive segment without having a memory.
    /// </summary>
    [TestMethod]
    public void DataDrop_WithoutMemory()
    {
        var module = new Module { DataCount = 1 };
        module.Data.Add(new Data { IsPassive = true, RawData = [1, 2, 3] });
        module.AddFunction(nameof(DropOnlyExports.Drop), [], new DataDrop(), new End());

        var exports = module.ToInstance<DropOnlyExports>().Exports;
        exports.Drop();
        exports.Drop();
    }

    /// <summary>
    /// Ensures that the instruction is rejected when the data count section or its segment are not there.
    /// </summary>
    [TestMethod]
    public void DataDrop_Invalid()
    {
        var noDataCount = new Module();
        noDataCount.Data.Add(new Data { IsPassive = true, RawData = [1] });
        noDataCount.AddFunction(nameof(DropOnlyExports.Drop), [], new DataDrop(), new End());
        Assert.ThrowsException<CompilerException>(() => noDataCount.ToInstance<object>());

        var wrongIndex = new Module { DataCount = 1 };
        wrongIndex.Data.Add(new Data { IsPassive = true, RawData = [1] });
        wrongIndex.AddFunction(nameof(DropOnlyExports.Drop), [], new DataDrop { DataIndex = 1 }, new End());
        Assert.ThrowsException<CompilerException>(() => wrongIndex.ToInstance<object>());
    }
}
