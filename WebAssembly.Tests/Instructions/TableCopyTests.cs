using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using WebAssembly.Runtime;
using static WebAssembly.Instructions.BulkMemoryTestHelper;

namespace WebAssembly.Instructions;

/// <summary>
/// Tests the <see cref="TableCopy"/> instruction.
/// </summary>
[TestClass]
public class TableCopyTests
{
    /// <summary>
    /// Ensures that the instruction is written in the encoding of the specification and read back as written.
    /// </summary>
    [TestMethod]
    public void TableCopy_BinaryRoundTrip()
    {
        // Body: [size, local count, 0xfc, opcode, destination table, source table, end].  300 takes two bytes as LEB128.
        CollectionAssert.AreEqual(new byte[] { 0x06, 0x00, 0xfc, 0x0e, 0x00, 0x00, 0x0b }, Body(new TableCopy(), new End())[^7..]);
        CollectionAssert.AreEqual(
            new byte[] { 0x07, 0x00, 0xfc, 0x0e, 0x01, 0xac, 0x02, 0x0b },
            Body(new TableCopy { DestinationTableIndex = 1, SourceTableIndex = 300 }, new End())[^8..]);

        var written = new TableCopy { DestinationTableIndex = 1, SourceTableIndex = 300 };
        var read = WithBody(written, new End()).BinaryRoundTrip().Codes[0].Code[0];

        Assert.IsInstanceOfType<TableCopy>(read);
        Assert.AreEqual(1u, ((TableCopy)read).DestinationTableIndex);
        Assert.AreEqual(300u, ((TableCopy)read).SourceTableIndex);
        Assert.AreEqual(written, read);
        Assert.AreEqual(written.GetHashCode(), read.GetHashCode());
        Assert.AreEqual("table.copy", read.ToString());
    }

    /// <summary>
    /// Ensures that both table indexes take part in the equality of the instruction.
    /// </summary>
    [TestMethod]
    public void TableCopy_Equals()
    {
        TestUtility.AreEqual<Instruction>(new TableCopy(), new TableCopy());
        TestUtility.AreEqual<Instruction>(
            new TableCopy { DestinationTableIndex = 1, SourceTableIndex = 2 },
            new TableCopy { DestinationTableIndex = 1, SourceTableIndex = 2 });
        TestUtility.AreNotEqual<Instruction>(new TableCopy(), new TableCopy { DestinationTableIndex = 1 });
        TestUtility.AreNotEqual<Instruction>(new TableCopy(), new TableCopy { SourceTableIndex = 1 });
        TestUtility.AreNotEqual<Instruction>(new TableCopy(), new TableInit());
    }

    /// <summary>
    /// Tests compilation and execution of the <see cref="TableCopy"/> instruction, from one table to another.
    /// </summary>
    [TestMethod]
    public void TableCopy_Compiled()
    {
        var module = BulkTableTestHelper.CreateModule();
        module.Elements.Add(new Element(1, 0, 1, 2));
        module.AddFunction(nameof(BulkTableExports.Test), new TableCopy { DestinationTableIndex = 1, SourceTableIndex = 0 });
        module.AddFunction(nameof(BulkTableExports.Drop), [], new End());

        using var compiled = module.ToInstance<BulkTableExports>();
        var exports = compiled.Exports;

        // The first table holds [null, 10, 11, 12]; the second is empty.
        exports.Test(3, 1, 3);
        Assert.AreEqual(10, exports.CallSecond(3));
        Assert.AreEqual(11, exports.CallSecond(4));
        Assert.AreEqual(12, exports.CallSecond(5));
        Assert.ThrowsException<NullReferenceException>(() => exports.CallSecond(2));

        // Empty entries are copied like any other.
        exports.Test(4, 0, 1);
        Assert.ThrowsException<NullReferenceException>(() => exports.CallSecond(4));

        // A range has to fit both tables, which differ in size, and nothing is copied when it does not.
        var x = Assert.ThrowsException<TableAccessOutOfRangeException>(() => exports.Test(0, 2, 3));
        Assert.AreEqual(2u, x.Index);
        Assert.AreEqual(3u, x.Length);
        x = Assert.ThrowsException<TableAccessOutOfRangeException>(() => exports.Test(5, 0, 2));
        Assert.AreEqual(5u, x.Index);
        Assert.AreEqual(2u, x.Length);
        Assert.AreEqual(12, exports.CallSecond(5));

        // An empty range may sit where a table ends, but not beyond.
        exports.Test(6, 4, 0);
        Assert.ThrowsException<TableAccessOutOfRangeException>(() => exports.Test(7, 0, 0));
        Assert.ThrowsException<TableAccessOutOfRangeException>(() => exports.Test(0, 5, 0));
    }

    /// <summary>
    /// Ensures that a copy within one table gives the same result whichever way its ranges overlap.
    /// </summary>
    [TestMethod]
    public void TableCopy_Overlapping()
    {
        var module = BulkTableTestHelper.CreateModule();
        module.Elements.Add(new Element(0, 0, 1, 2) { Index = 1 });
        module.AddFunction(nameof(BulkTableExports.Test), new TableCopy { DestinationTableIndex = 1, SourceTableIndex = 1 });
        module.AddFunction(nameof(BulkTableExports.Drop), [], new End());

        using var compiled = module.ToInstance<BulkTableExports>();
        var exports = compiled.Exports;

        // [10, 11, 12, -, -, -] becomes [10, 10, 11, 12, -, -] ...
        exports.Test(1, 0, 3);
        Assert.AreEqual(10, exports.CallSecond(0));
        Assert.AreEqual(10, exports.CallSecond(1));
        Assert.AreEqual(11, exports.CallSecond(2));
        Assert.AreEqual(12, exports.CallSecond(3));

        // ... and then [10, 11, 12, 12, -, -].
        exports.Test(0, 1, 3);
        Assert.AreEqual(10, exports.CallSecond(0));
        Assert.AreEqual(11, exports.CallSecond(1));
        Assert.AreEqual(12, exports.CallSecond(2));
        Assert.AreEqual(12, exports.CallSecond(3));
    }

    /// <summary>
    /// Ensures that <see cref="FunctionTable.CopyFrom(FunctionTable, uint, uint, uint)"/> and its counterpart for arrays,
    /// which the instructions are built on, can be used directly.
    /// </summary>
    [TestMethod]
    public void TableCopy_FunctionTableCopyFrom()
    {
        Func<int> one = () => 1, two = () => 2;

        var source = new FunctionTable(3);
        source[0] = one;
        source[2] = two;

        var destination = new FunctionTable(4);
        destination.CopyFrom(source, 1, 0, 3);
        Assert.IsNull(destination[0]);
        Assert.AreSame(one, destination[1]);
        Assert.IsNull(destination[2]);
        Assert.AreSame(two, destination[3]);

        destination.CopyFrom(new Delegate?[] { two, null, one }, 0, 1, 2);
        Assert.IsNull(destination[0]);
        Assert.AreSame(one, destination[1]);

        // A slot takes a function of another type than the one it held, as a table of function references has to.
        Action other = () => { };
        destination[1] = other;
        Assert.AreSame(other, destination[1]);

        Assert.ThrowsException<ArgumentNullException>(() => destination.CopyFrom((FunctionTable)null!, 0, 0, 0));
        Assert.ThrowsException<TableAccessOutOfRangeException>(() => destination.CopyFrom(source, 2, 0, 3));
        Assert.ThrowsException<TableAccessOutOfRangeException>(() => destination.CopyFrom((Delegate?[]?)null, 0, 0, 1));
        destination.CopyFrom((Delegate?[]?)null, 4, 0, 0);
    }
}
