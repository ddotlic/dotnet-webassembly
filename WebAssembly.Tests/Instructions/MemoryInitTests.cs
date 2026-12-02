using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;
using WebAssembly.Runtime;
using static WebAssembly.Instructions.BulkMemoryTestHelper;

namespace WebAssembly.Instructions;

/// <summary>
/// Tests the <see cref="MemoryInit"/> instruction.
/// </summary>
[TestClass]
public class MemoryInitTests
{
    /// <summary>
    /// The exports of <see cref="MemoryInit_Compiled"/>, whose <see cref="BulkMemoryExports.Test"/> copies from the passive segment to the second memory.
    /// </summary>
    public abstract class InitExports : BulkMemoryExports
    {
        /// <summary>
        /// Copies from the other segment of the test to the second memory.
        /// </summary>
        public abstract void Other(int address, int offset, int length);
    }

    /// <summary>
    /// Ensures that the instruction is written in the encoding of the specification and read back as written.
    /// </summary>
    [TestMethod]
    public void MemoryInit_BinaryRoundTrip()
    {
        // Body: [size, local count, 0xfc, opcode, data index, memory index, end].  300 takes two bytes as LEB128.
        CollectionAssert.AreEqual(new byte[] { 0x06, 0x00, 0xfc, 0x08, 0x00, 0x00, 0x0b }, Body(new MemoryInit(), new End())[^7..]);
        CollectionAssert.AreEqual(
            new byte[] { 0x07, 0x00, 0xfc, 0x08, 0xac, 0x02, 0x01, 0x0b },
            Body(new MemoryInit { DataIndex = 300, MemoryIndex = 1 }, new End())[^8..]);

        var written = new MemoryInit { DataIndex = 2, MemoryIndex = 300 };
        var read = WithBody(written, new End()).BinaryRoundTrip().Codes[0].Code[0];

        Assert.IsInstanceOfType<MemoryInit>(read);
        Assert.AreEqual(2u, ((MemoryInit)read).DataIndex);
        Assert.AreEqual(300u, ((MemoryInit)read).MemoryIndex);
        Assert.AreEqual(written, read);
        Assert.AreEqual(written.GetHashCode(), read.GetHashCode());
        Assert.AreEqual("memory.init", read.ToString());
    }

    /// <summary>
    /// Ensures that both indexes take part in the equality of the instruction.
    /// </summary>
    [TestMethod]
    public void MemoryInit_Equals()
    {
        TestUtility.AreEqual<Instruction>(new MemoryInit(), new MemoryInit());
        TestUtility.AreEqual<Instruction>(new MemoryInit { DataIndex = 1, MemoryIndex = 2 }, new MemoryInit { DataIndex = 1, MemoryIndex = 2 });
        TestUtility.AreNotEqual<Instruction>(new MemoryInit(), new MemoryInit { DataIndex = 1 });
        TestUtility.AreNotEqual<Instruction>(new MemoryInit(), new MemoryInit { MemoryIndex = 1 });
        TestUtility.AreNotEqual<Instruction>(new MemoryInit { DataIndex = 1, MemoryIndex = 2 }, new MemoryInit { DataIndex = 2, MemoryIndex = 1 });
    }

    private static Module WithSegments()
    {
        var module = new Module { DataCount = 2 };
        module.Memories.Add(new Memory(1, 1));
        module.Memories.Add(new Memory(1, 1));
        module.Exports.Add(new Export(nameof(InitExports.First), 0, ExternalKind.Memory));
        module.Exports.Add(new Export(nameof(InitExports.Second), 1, ExternalKind.Memory));
        module.Data.Add(new Data { IsPassive = true, RawData = [1, 2, 3, 4] });
        module.Data.Add(new Data
        {
            InitializerExpression = [new Int32Constant(8), new End()],
            RawData = [9, 9],
        });
        return module;
    }

    /// <summary>
    /// Tests compilation and execution of the <see cref="MemoryInit"/> instruction.
    /// </summary>
    [TestMethod]
    public void MemoryInit_Compiled()
    {
        var module = WithSegments();
        module.AddFunction(nameof(InitExports.Test), new MemoryInit { DataIndex = 0, MemoryIndex = 1 });
        module.AddFunction(nameof(InitExports.Other), new MemoryInit { DataIndex = 1, MemoryIndex = 1 });

        using var compiled = module.ToInstance<InitExports>();
        var exports = compiled.Exports;
        var first = exports.First;
        var second = exports.Second;

        // Creating the instance writes the active segment to its memory, and the passive one nowhere.
        CollectionAssert.AreEqual(new byte[] { 0, 9, 9, 0 }, ReadBytes(first, 7, 4));
        Assert.IsTrue(ReadBytes(second, 0, PageSize).All(b => b == 0));

        exports.Test(4, 1, 2);
        CollectionAssert.AreEqual(new byte[] { 0, 2, 3, 0 }, ReadBytes(second, 3, 4));
        CollectionAssert.AreEqual(new byte[] { 0, 9, 9, 0 }, ReadBytes(first, 7, 4));
        Assert.IsTrue(ReadBytes(first, 0, 7).All(b => b == 0), "The copy reached the first memory.");

        // The segment can be used again, and in full up to where the memory ends.
        exports.Test(PageSize - 4, 0, 4);
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3, 4 }, ReadBytes(second, PageSize - 4, 4));

        // A range that does not fit the memory is not written at all, not even the part of it that is within the memory.
        var x = Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Test(PageSize - 2, 0, 3));
        Assert.AreEqual((uint)PageSize - 2, x.Offset);
        Assert.AreEqual(3u, x.Length);
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3, 4 }, ReadBytes(second, PageSize - 4, 4));

        // Neither is one that does not fit the segment.
        x = Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Test(16, 2, 3));
        Assert.AreEqual(2u, x.Offset);
        Assert.AreEqual(3u, x.Length);
        CollectionAssert.AreEqual(new byte[4], ReadBytes(second, 16, 4));

        // The sum of an address and the length does not fit 32 bits.
        Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Test(-1, 0, 2));
        Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Test(0, -1, 2));
        Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Test(0, 0, -1));

        // An empty range can be where the memory or the segment ends, but not beyond.
        exports.Test(PageSize, 0, 0);
        exports.Test(0, 4, 0);
        Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Test(PageSize + 1, 0, 0));
        Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Test(0, 5, 0));

        // An active segment has no bytes left once the instance exists.
        exports.Other(0, 0, 0);
        Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Other(0, 0, 1));
        Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Other(0, 1, 0));
        CollectionAssert.AreEqual(new byte[3], ReadBytes(second, 0, 3));
    }

    /// <summary>
    /// Ensures that nothing can be copied to a memory without pages, and nothing from a segment without bytes.
    /// </summary>
    [TestMethod]
    public void MemoryInit_EmptyMemoryAndSegment()
    {
        var module = new Module { DataCount = 2 };
        module.Memories.Add(new Memory(0, 0));
        module.Memories.Add(new Memory(1, 1));
        module.Exports.Add(new Export(nameof(InitExports.First), 0, ExternalKind.Memory));
        module.Exports.Add(new Export(nameof(InitExports.Second), 1, ExternalKind.Memory));
        module.Data.Add(new Data { IsPassive = true, RawData = [1] });
        module.Data.Add(new Data { IsPassive = true });
        module.AddFunction(nameof(InitExports.Test), new MemoryInit { DataIndex = 0, MemoryIndex = 0 });
        module.AddFunction(nameof(InitExports.Other), new MemoryInit { DataIndex = 1, MemoryIndex = 1 });

        using var compiled = module.ToInstance<InitExports>();
        var exports = compiled.Exports;

        exports.Test(0, 0, 0);
        exports.Test(0, 1, 0);
        Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Test(0, 0, 1));
        Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Test(1, 0, 0));

        exports.Other(0, 0, 0);
        Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Other(0, 0, 1));
        Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => exports.Other(0, 1, 0));
    }

    /// <summary>
    /// Ensures that the instruction is rejected when the data count section, its segment or its memory are not there.
    /// </summary>
    [TestMethod]
    public void MemoryInit_Invalid()
    {
        {
            // Without the data count section, the segments are not known when the code is read.
            var module = WithSegments();
            module.DataCount = null;
            module.AddFunction(nameof(InitExports.Test), new MemoryInit());
            Assert.ThrowsException<CompilerException>(() => module.ToInstance<object>());
        }

        {
            var module = WithSegments();
            module.AddFunction(nameof(InitExports.Test), new MemoryInit { DataIndex = 2 });
            Assert.ThrowsException<CompilerException>(() => module.ToInstance<object>());
        }

        {
            var module = WithSegments();
            module.AddFunction(nameof(InitExports.Test), new MemoryInit { MemoryIndex = 2 });
            Assert.ThrowsException<CompilerException>(() => module.ToInstance<object>());
        }

        {
            // The data count section has to tell the truth about the data section.
            var module = WithSegments();
            module.DataCount = 3;
            module.AddFunction(nameof(InitExports.Test), new MemoryInit { DataIndex = 2 });
            Assert.ThrowsException<ModuleLoadException>(() => module.ToInstance<object>());
        }

        {
            var module = WithSegments();
            module.Data.Clear();
            module.AddFunction(nameof(InitExports.Test), new MemoryInit());
            Assert.ThrowsException<ModuleLoadException>(() => module.ToInstance<object>());
        }
    }
}
