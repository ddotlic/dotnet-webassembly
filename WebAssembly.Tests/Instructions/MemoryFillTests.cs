using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;
using WebAssembly.Runtime;
using static WebAssembly.Instructions.BulkMemoryTestHelper;

namespace WebAssembly.Instructions;

/// <summary>
/// Tests the <see cref="MemoryFill"/> instruction.
/// </summary>
[TestClass]
public class MemoryFillTests
{
    /// <summary>
    /// Ensures that the instruction is written in the encoding of the specification and read back as written.
    /// </summary>
    [TestMethod]
    public void MemoryFill_BinaryRoundTrip()
    {
        // Body: [size, local count, 0xfc, opcode, memory index, end].  300 takes two bytes as LEB128.
        CollectionAssert.AreEqual(new byte[] { 0x05, 0x00, 0xfc, 0x0b, 0x00, 0x0b }, Body(new MemoryFill(), new End())[^6..]);
        CollectionAssert.AreEqual(new byte[] { 0x06, 0x00, 0xfc, 0x0b, 0xac, 0x02, 0x0b }, Body(new MemoryFill { MemoryIndex = 300 }, new End())[^7..]);

        var written = new MemoryFill { MemoryIndex = 300 };
        var read = WithBody(written, new End()).BinaryRoundTrip().Codes[0].Code[0];

        Assert.IsInstanceOfType<MemoryFill>(read);
        Assert.AreEqual(300u, ((MemoryFill)read).MemoryIndex);
        Assert.AreEqual(written, read);
        Assert.AreEqual(written.GetHashCode(), read.GetHashCode());
        Assert.AreEqual("memory.fill", read.ToString());
    }

    /// <summary>
    /// Ensures that the memory index takes part in the equality of the instruction.
    /// </summary>
    [TestMethod]
    public void MemoryFill_Equals()
    {
        TestUtility.AreEqual<Instruction>(new MemoryFill(), new MemoryFill());
        TestUtility.AreEqual<Instruction>(new MemoryFill { MemoryIndex = 1 }, new MemoryFill { MemoryIndex = 1 });
        TestUtility.AreNotEqual<Instruction>(new MemoryFill(), new MemoryFill { MemoryIndex = 1 });
        TestUtility.AreNotEqual<Instruction>(new MemoryFill(), new MemoryCopy());
    }

    /// <summary>
    /// Tests compilation and execution of the <see cref="MemoryFill"/> instruction.
    /// </summary>
    [TestMethod]
    public void MemoryFill_Compiled()
    {
        var module = new Module();
        module.Memories.Add(new Memory(1, 1));
        module.Memories.Add(new Memory(1, 1));
        module.Exports.Add(new Export(nameof(BulkMemoryExports.First), 0, ExternalKind.Memory));
        module.Exports.Add(new Export(nameof(BulkMemoryExports.Second), 1, ExternalKind.Memory));
        module.AddFunction(nameof(BulkMemoryExports.Test), new MemoryFill { MemoryIndex = 1 });

        using var compiled = module.ToInstance<BulkMemoryExports>();
        var exports = compiled.Exports;
        var second = exports.Second;

        exports.Test(1, 0xff, 3);
        CollectionAssert.AreEqual(new byte[] { 0, 0xff, 0xff, 0xff, 0 }, ReadBytes(second, 0, 5));
        Assert.IsTrue(ReadBytes(exports.First, 0, PageSize).All(b => b == 0), "The fill reached the first memory.");

        // Only the low 8 bits of the value are used.
        exports.Test(0, 0xbbaa, 2);
        CollectionAssert.AreEqual(new byte[] { 0xaa, 0xaa, 0xff, 0xff, 0 }, ReadBytes(second, 0, 5));

        exports.Test(0, 0x55, PageSize);
        Assert.IsTrue(ReadBytes(second, 0, PageSize).All(b => b == 0x55));

        // A range that does not fit is not written at all, not even the part of it that is within the memory.
        var x = Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Test(PageSize - 0x100, 1, 0x101));
        Assert.AreEqual((uint)PageSize - 0x100, x.Offset);
        Assert.AreEqual(0x101u, x.Length);
        Assert.IsTrue(ReadBytes(second, 0, PageSize).All(b => b == 0x55));

        // The sum of the address and the length does not fit 32 bits.
        Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Test(-1, 1, 2));
        Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Test(2, 1, -1));

        // An empty range can be where the memory ends, but not beyond.
        exports.Test(PageSize, 1, 0);
        Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Test(PageSize + 1, 1, 0));
        Assert.IsTrue(ReadBytes(second, 0, PageSize).All(b => b == 0x55));
    }

    /// <summary>
    /// Ensures that a memory without pages can be filled with nothing.
    /// </summary>
    [TestMethod]
    public void MemoryFill_EmptyMemory()
    {
        var module = new Module();
        module.Memories.Add(new Memory(0, 0));
        module.Memories.Add(new Memory(0, 0));
        module.Exports.Add(new Export(nameof(BulkMemoryExports.First), 0, ExternalKind.Memory));
        module.Exports.Add(new Export(nameof(BulkMemoryExports.Second), 1, ExternalKind.Memory));
        module.AddFunction(nameof(BulkMemoryExports.Test), new MemoryFill());

        using var compiled = module.ToInstance<BulkMemoryExports>();
        var exports = compiled.Exports;

        exports.Test(0, 1, 0);
        Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Test(0, 1, 1));
        Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Test(1, 1, 0));
    }

    /// <summary>
    /// Ensures that the instruction is rejected when its memory does not exist or its operands are not there.
    /// </summary>
    [TestMethod]
    public void MemoryFill_Invalid()
    {
        var noMemory = new Module();
        noMemory.AddFunction(nameof(BulkMemoryExports.Test), new MemoryFill());
        Assert.ThrowsException<CompilerException>(() => noMemory.ToInstance<object>());

        var wrongIndex = new Module();
        wrongIndex.Memories.Add(new Memory(1, 1));
        wrongIndex.AddFunction(nameof(BulkMemoryExports.Test), new MemoryFill { MemoryIndex = 1 });
        Assert.ThrowsException<CompilerException>(() => wrongIndex.ToInstance<object>());

        var missingOperand = new Module();
        missingOperand.Memories.Add(new Memory(1, 1));
        missingOperand.AddFunction(nameof(BulkMemoryExports.Test), [],
            new Int32Constant(0),
            new Int32Constant(0),
            new MemoryFill(),
            new End());
        Assert.ThrowsException<StackTooSmallException>(() => missingOperand.ToInstance<object>());

        var wrongType = new Module();
        wrongType.Memories.Add(new Memory(1, 1));
        wrongType.AddFunction(nameof(BulkMemoryExports.Test), [],
            new Int32Constant(0),
            new Int32Constant(0),
            new Int64Constant(0),
            new MemoryFill(),
            new End());
        Assert.ThrowsException<StackTypeInvalidException>(() => wrongType.ToInstance<object>());
    }
}
