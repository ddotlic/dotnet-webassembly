using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;
using WebAssembly.Runtime;
using static WebAssembly.Instructions.BulkMemoryTestHelper;

namespace WebAssembly.Instructions;

/// <summary>
/// Tests the <see cref="MemoryCopy"/> instruction.
/// </summary>
[TestClass]
public class MemoryCopyTests
{
    /// <summary>
    /// The exports of <see cref="MemoryCopy_Compiled"/>, whose <see cref="BulkMemoryExports.Test"/> copies from the first memory to the second.
    /// </summary>
    public abstract class CopyExports : BulkMemoryExports
    {
        /// <summary>
        /// Copies within the second memory.
        /// </summary>
        public abstract void Within(int destination, int source, int length);
    }

    /// <summary>
    /// Ensures that the instruction is written in the encoding of the specification and read back as written.
    /// </summary>
    [TestMethod]
    public void MemoryCopy_BinaryRoundTrip()
    {
        // Body: [size, local count, 0xfc, opcode, destination memory index, source memory index, end].  300 takes two bytes as LEB128.
        CollectionAssert.AreEqual(new byte[] { 0x06, 0x00, 0xfc, 0x0a, 0x00, 0x00, 0x0b }, Body(new MemoryCopy(), new End())[^7..]);
        CollectionAssert.AreEqual(
            new byte[] { 0x07, 0x00, 0xfc, 0x0a, 0x01, 0xac, 0x02, 0x0b },
            Body(new MemoryCopy { DestinationMemoryIndex = 1, SourceMemoryIndex = 300 }, new End())[^8..]);

        var written = new MemoryCopy { DestinationMemoryIndex = 300, SourceMemoryIndex = 2 };
        var read = WithBody(written, new End()).BinaryRoundTrip().Codes[0].Code[0];

        Assert.IsInstanceOfType<MemoryCopy>(read);
        Assert.AreEqual(300u, ((MemoryCopy)read).DestinationMemoryIndex);
        Assert.AreEqual(2u, ((MemoryCopy)read).SourceMemoryIndex);
        Assert.AreEqual(written, read);
        Assert.AreEqual(written.GetHashCode(), read.GetHashCode());
        Assert.AreEqual("memory.copy", read.ToString());
    }

    /// <summary>
    /// Ensures that both memory indexes take part in the equality of the instruction.
    /// </summary>
    [TestMethod]
    public void MemoryCopy_Equals()
    {
        TestUtility.AreEqual<Instruction>(new MemoryCopy(), new MemoryCopy());
        TestUtility.AreEqual<Instruction>(
            new MemoryCopy { DestinationMemoryIndex = 1, SourceMemoryIndex = 2 },
            new MemoryCopy { DestinationMemoryIndex = 1, SourceMemoryIndex = 2 });
        TestUtility.AreNotEqual<Instruction>(new MemoryCopy(), new MemoryCopy { DestinationMemoryIndex = 1 });
        TestUtility.AreNotEqual<Instruction>(new MemoryCopy(), new MemoryCopy { SourceMemoryIndex = 1 });
        TestUtility.AreNotEqual<Instruction>(
            new MemoryCopy { DestinationMemoryIndex = 1, SourceMemoryIndex = 2 },
            new MemoryCopy { DestinationMemoryIndex = 2, SourceMemoryIndex = 1 });
    }

    /// <summary>
    /// Tests compilation and execution of the <see cref="MemoryCopy"/> instruction.
    /// </summary>
    [TestMethod]
    public void MemoryCopy_Compiled()
    {
        // The second memory is a page larger than the first, so the same address is valid in one and not in the other.
        var module = new Module();
        module.Memories.Add(new Memory(1, 1));
        module.Memories.Add(new Memory(2, 2));
        module.Exports.Add(new Export(nameof(CopyExports.First), 0, ExternalKind.Memory));
        module.Exports.Add(new Export(nameof(CopyExports.Second), 1, ExternalKind.Memory));
        module.AddFunction(nameof(CopyExports.Test), new MemoryCopy { DestinationMemoryIndex = 1, SourceMemoryIndex = 0 });
        module.AddFunction(nameof(CopyExports.Within), new MemoryCopy { DestinationMemoryIndex = 1, SourceMemoryIndex = 1 });

        using var compiled = module.ToInstance<CopyExports>();
        var exports = compiled.Exports;
        var first = exports.First;
        var second = exports.Second;

        var source = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
        WriteBytes(first, 0, source);

        exports.Test(16, 2, 4);
        CollectionAssert.AreEqual(new byte[] { 0, 3, 4, 5, 6, 0 }, ReadBytes(second, 15, 6));
        CollectionAssert.AreEqual(source, ReadBytes(first, 0, 8));
        Assert.IsTrue(ReadBytes(first, 8, PageSize - 8).All(b => b == 0), "The copy wrote to the first memory.");

        // Overlapping ranges are copied as if through a buffer, whichever of them comes first.
        exports.Within(18, 16, 4);
        CollectionAssert.AreEqual(new byte[] { 0, 3, 4, 3, 4, 5, 6, 0 }, ReadBytes(second, 15, 8));
        exports.Within(16, 17, 5);
        CollectionAssert.AreEqual(new byte[] { 0, 4, 3, 4, 5, 6, 6, 0 }, ReadBytes(second, 15, 8));

        // Each range is checked against its own memory.
        exports.Test(PageSize, 0, 8);
        CollectionAssert.AreEqual(source, ReadBytes(second, PageSize, 8));
        var x = Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Test(0, PageSize - 2, 3));
        Assert.AreEqual((uint)PageSize - 2, x.Offset);
        Assert.AreEqual(3u, x.Length);
        x = Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Test(PageSize * 2 - 2, 0, 3));
        Assert.AreEqual((uint)PageSize * 2 - 2, x.Offset);
        Assert.AreEqual(3u, x.Length);

        // A range that does not fit is not written at all, not even the part of it that is within the memory.
        CollectionAssert.AreEqual(new byte[2], ReadBytes(second, PageSize * 2 - 2, 2));

        // The sum of an address and the length does not fit 32 bits.
        Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Test(-1, 0, 2));
        Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Test(0, -1, 2));
        Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Test(0, 0, -1));

        // An empty range can be where its memory ends, but not beyond.
        exports.Test(PageSize * 2, PageSize, 0);
        Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Test(PageSize * 2 + 1, 0, 0));
        Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Test(0, PageSize + 1, 0));
    }

    /// <summary>
    /// Ensures that nothing can be copied between memories without pages.
    /// </summary>
    [TestMethod]
    public void MemoryCopy_EmptyMemory()
    {
        var module = new Module();
        module.Memories.Add(new Memory(0, 0));
        module.Memories.Add(new Memory(0, 0));
        module.Exports.Add(new Export(nameof(BulkMemoryExports.First), 0, ExternalKind.Memory));
        module.Exports.Add(new Export(nameof(BulkMemoryExports.Second), 1, ExternalKind.Memory));
        module.AddFunction(nameof(BulkMemoryExports.Test), new MemoryCopy { DestinationMemoryIndex = 1 });

        using var compiled = module.ToInstance<BulkMemoryExports>();
        var exports = compiled.Exports;

        exports.Test(0, 0, 0);
        Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Test(0, 0, 1));
        Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Test(1, 0, 0));
        Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Test(0, 1, 0));
    }

    /// <summary>
    /// Ensures that the instruction is rejected when one of its memories does not exist.
    /// </summary>
    [TestMethod]
    public void MemoryCopy_Invalid()
    {
        var noMemory = new Module();
        noMemory.AddFunction(nameof(BulkMemoryExports.Test), new MemoryCopy());
        Assert.ThrowsException<CompilerException>(() => noMemory.ToInstance<object>());

        var wrongDestination = new Module();
        wrongDestination.Memories.Add(new Memory(1, 1));
        wrongDestination.AddFunction(nameof(BulkMemoryExports.Test), new MemoryCopy { DestinationMemoryIndex = 1 });
        Assert.ThrowsException<CompilerException>(() => wrongDestination.ToInstance<object>());

        var wrongSource = new Module();
        wrongSource.Memories.Add(new Memory(1, 1));
        wrongSource.AddFunction(nameof(BulkMemoryExports.Test), new MemoryCopy { SourceMemoryIndex = 1 });
        Assert.ThrowsException<CompilerException>(() => wrongSource.ToInstance<object>());
    }
}
