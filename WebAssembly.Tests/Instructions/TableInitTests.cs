using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using WebAssembly.Runtime;
using static WebAssembly.Instructions.BulkMemoryTestHelper;

namespace WebAssembly.Instructions;

/// <summary>
/// Tests the <see cref="TableInit"/> instruction.
/// </summary>
[TestClass]
public class TableInitTests
{
    /// <summary>
    /// Ensures that the instruction is written in the encoding of the specification and read back as written.
    /// </summary>
    [TestMethod]
    public void TableInit_BinaryRoundTrip()
    {
        // Body: [size, local count, 0xfc, opcode, element index, table index, end].  300 takes two bytes as LEB128.
        CollectionAssert.AreEqual(new byte[] { 0x06, 0x00, 0xfc, 0x0c, 0x00, 0x00, 0x0b }, Body(new TableInit(), new End())[^7..]);
        CollectionAssert.AreEqual(
            new byte[] { 0x07, 0x00, 0xfc, 0x0c, 0xac, 0x02, 0x01, 0x0b },
            Body(new TableInit { ElementIndex = 300, TableIndex = 1 }, new End())[^8..]);

        var written = new TableInit { ElementIndex = 300, TableIndex = 1 };
        var read = WithBody(written, new End()).BinaryRoundTrip().Codes[0].Code[0];

        Assert.IsInstanceOfType<TableInit>(read);
        Assert.AreEqual(300u, ((TableInit)read).ElementIndex);
        Assert.AreEqual(1u, ((TableInit)read).TableIndex);
        Assert.AreEqual(written, read);
        Assert.AreEqual(written.GetHashCode(), read.GetHashCode());
        Assert.AreEqual("table.init", read.ToString());
    }

    /// <summary>
    /// Ensures that both indexes take part in the equality of the instruction.
    /// </summary>
    [TestMethod]
    public void TableInit_Equals()
    {
        TestUtility.AreEqual<Instruction>(new TableInit(), new TableInit());
        TestUtility.AreEqual<Instruction>(new TableInit { ElementIndex = 1, TableIndex = 2 }, new TableInit { ElementIndex = 1, TableIndex = 2 });
        TestUtility.AreNotEqual<Instruction>(new TableInit(), new TableInit { ElementIndex = 1 });
        TestUtility.AreNotEqual<Instruction>(new TableInit(), new TableInit { TableIndex = 1 });
        TestUtility.AreNotEqual<Instruction>(new TableInit(), new TableCopy());
    }

    /// <summary>
    /// Tests compilation and execution of the <see cref="TableInit"/> instruction.
    /// </summary>
    [TestMethod]
    public void TableInit_Compiled()
    {
        var module = BulkTableTestHelper.CreateModule();

        // An active segment, which has nothing left to copy once the instance exists, then the passive one under test,
        // written as expressions so that it can hold a null.
        module.Elements.Add(new Element(0, 2));
        module.Elements.Add(new Element { Mode = ElementMode.Passive, References = [0, null, 1, 2] });
        module.AddFunction(nameof(BulkTableExports.Test), new TableInit { ElementIndex = 1, TableIndex = 1 });
        module.AddFunction(nameof(BulkTableExports.Drop), [], new End());

        using var compiled = module.ToInstance<BulkTableExports>();
        var exports = compiled.Exports;

        // The active segment went to the first table; the second starts out empty.
        Assert.AreEqual(12, exports.CallFirst(0));
        Assert.ThrowsException<NullReferenceException>(() => exports.CallSecond(0));

        exports.Test(2, 0, 4);
        Assert.AreEqual(10, exports.CallSecond(2));
        Assert.ThrowsException<NullReferenceException>(() => exports.CallSecond(3));
        Assert.AreEqual(11, exports.CallSecond(4));
        Assert.AreEqual(12, exports.CallSecond(5));
        Assert.ThrowsException<NullReferenceException>(() => exports.CallSecond(1));

        // Part of the segment, somewhere else.
        exports.Test(0, 2, 2);
        Assert.AreEqual(11, exports.CallSecond(0));
        Assert.AreEqual(12, exports.CallSecond(1));

        // A range has to fit both the segment and the table, and nothing is written when it does not.
        var x = Assert.ThrowsException<TableAccessOutOfRangeException>(() => exports.Test(0, 3, 2));
        Assert.AreEqual(3u, x.Index);
        Assert.AreEqual(2u, x.Length);
        x = Assert.ThrowsException<TableAccessOutOfRangeException>(() => exports.Test(4, 0, 3));
        Assert.AreEqual(4u, x.Index);
        Assert.AreEqual(3u, x.Length);
        Assert.AreEqual(11, exports.CallSecond(4));
        Assert.AreEqual(12, exports.CallSecond(5));

        // An empty range may sit where the table or the segment ends, but not beyond.
        exports.Test(6, 4, 0);
        Assert.ThrowsException<TableAccessOutOfRangeException>(() => exports.Test(7, 0, 0));
        Assert.ThrowsException<TableAccessOutOfRangeException>(() => exports.Test(0, 5, 0));
    }

    /// <summary>
    /// Ensures that an active segment and a declarative one have nothing to copy, and that indexes are checked.
    /// </summary>
    [TestMethod]
    public void TableInit_SegmentsThatAreNotPassive()
    {
        foreach (var mode in new[] { ElementMode.Active, ElementMode.Declarative })
        {
            var module = BulkTableTestHelper.CreateModule();
            var segment = new Element(0, 0, 1);
            segment.Mode = mode;
            module.Elements.Add(segment);
            module.AddFunction(nameof(BulkTableExports.Test), new TableInit());
            module.AddFunction(nameof(BulkTableExports.Drop), [], new ElementDrop(), new End());

            using var compiled = module.ToInstance<BulkTableExports>();
            var exports = compiled.Exports;

            exports.Test(0, 0, 0);
            Assert.ThrowsException<TableAccessOutOfRangeException>(() => exports.Test(0, 0, 1), mode.ToString());

            // Discarding such a segment is allowed and changes nothing.
            exports.Drop();
            exports.Test(0, 0, 0);
        }

        {
            var module = BulkTableTestHelper.CreateModule();
            module.AddFunction(nameof(BulkTableExports.Test), new TableInit());
            StringAssert.Contains(Assert.ThrowsException<CompilerException>(() => module.ToInstance<BulkTableExports>()).Message, "Element segment index 0 is out of range");
        }

        {
            var module = BulkTableTestHelper.CreateModule();
            module.Elements.Add(new Element { Mode = ElementMode.Passive, Elements = [0] });
            module.AddFunction(nameof(BulkTableExports.Test), new TableInit { TableIndex = 2 });
            StringAssert.Contains(Assert.ThrowsException<CompilerException>(() => module.ToInstance<BulkTableExports>()).Message, "Table index 2 is out of range");
        }
    }
}
