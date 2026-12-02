using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;
using System.Linq;
using WebAssembly.Runtime;
using static WebAssembly.Instructions.BulkMemoryTestHelper;

namespace WebAssembly.Instructions;

/// <summary>
/// Tests the <see cref="ElementDrop"/> instruction, and the forms of element segment that came with it.
/// </summary>
[TestClass]
public class ElementDropTests
{
    /// <summary>
    /// Ensures that the instruction is written in the encoding of the specification and read back as written.
    /// </summary>
    [TestMethod]
    public void ElementDrop_BinaryRoundTrip()
    {
        // Body: [size, local count, 0xfc, opcode, element index, end].  300 takes two bytes as LEB128.
        CollectionAssert.AreEqual(new byte[] { 0x05, 0x00, 0xfc, 0x0d, 0x00, 0x0b }, Body(new ElementDrop(), new End())[^6..]);
        CollectionAssert.AreEqual(new byte[] { 0x06, 0x00, 0xfc, 0x0d, 0xac, 0x02, 0x0b }, Body(new ElementDrop { ElementIndex = 300 }, new End())[^7..]);

        var written = new ElementDrop { ElementIndex = 300 };
        var read = WithBody(written, new End()).BinaryRoundTrip().Codes[0].Code[0];

        Assert.IsInstanceOfType<ElementDrop>(read);
        Assert.AreEqual(300u, ((ElementDrop)read).ElementIndex);
        Assert.AreEqual(written, read);
        Assert.AreEqual(written.GetHashCode(), read.GetHashCode());
        Assert.AreEqual("elem.drop", read.ToString());
    }

    /// <summary>
    /// Ensures that the element index takes part in the equality of the instruction.
    /// </summary>
    [TestMethod]
    public void ElementDrop_Equals()
    {
        TestUtility.AreEqual<Instruction>(new ElementDrop(), new ElementDrop());
        TestUtility.AreEqual<Instruction>(new ElementDrop { ElementIndex = 1 }, new ElementDrop { ElementIndex = 1 });
        TestUtility.AreNotEqual<Instruction>(new ElementDrop(), new ElementDrop { ElementIndex = 1 });
        TestUtility.AreNotEqual<Instruction>(new ElementDrop(), new DataDrop());
    }

    /// <summary>
    /// Tests compilation and execution of the <see cref="ElementDrop"/> instruction.
    /// </summary>
    [TestMethod]
    public void ElementDrop_Compiled()
    {
        var module = BulkTableTestHelper.CreateModule();
        module.Elements.Add(new Element { Mode = ElementMode.Passive, Elements = [0, 1, 2] });
        module.AddFunction(nameof(BulkTableExports.Test), new TableInit());
        module.AddFunction(nameof(BulkTableExports.Drop), [], new ElementDrop(), new End());

        // Every instance has segments of its own.
        var create = module.Compile<BulkTableExports>();
        using var compiled = create(new ImportDictionary());
        using var untouched = create(new ImportDictionary());
        var exports = compiled.Exports;

        exports.Test(0, 0, 3);
        Assert.AreEqual(12, exports.CallFirst(2));

        exports.Drop();

        // What is left of the segment is an empty range at its start.
        exports.Test(3, 0, 0);
        Assert.ThrowsException<TableAccessOutOfRangeException>(() => exports.Test(3, 0, 1));
        Assert.ThrowsException<TableAccessOutOfRangeException>(() => exports.Test(3, 1, 0));

        // What was copied before stays, and dropping it again changes nothing.
        Assert.AreEqual(12, exports.CallFirst(2));
        exports.Drop();
        exports.Test(3, 0, 0);

        untouched.Exports.Test(1, 1, 2);
        Assert.AreEqual(12, untouched.Exports.CallFirst(2));
    }

    /// <summary>
    /// Ensures that every form of element segment is written in the encoding of the specification and read back as written.
    /// </summary>
    [TestMethod]
    public void ElementDrop_SegmentEncodings()
    {
        static byte[] Section(Element element)
        {
            var module = new Module();
            module.Elements.Add(element);
            var binary = ToBinary(module);
            Assert.AreEqual(0x09, binary[8], "The element section was expected right after the preamble.");

            Element read;
            using (var stream = new MemoryStream(binary))
                read = Module.ReadFromBinary(stream).Elements.Single();

            Assert.AreEqual(element.Mode, read.Mode);
            Assert.AreEqual(element.Index, read.Index);
            CollectionAssert.AreEqual(element.Elements.ToArray(), read.Elements.ToArray());
            CollectionAssert.AreEqual(element.References?.ToArray(), read.References?.ToArray());
            if (element.Mode == ElementMode.Active)
                Assert.IsTrue(element.InitializerExpression.SequenceEqual(read.InitializerExpression));

            return binary[11..]; // Past the section id, its size and the count of segments.
        }

        // Each starts with its kind: 0 to 3 hold function indices, 4 to 7 hold expressions; odd kinds are not active.
        CollectionAssert.AreEqual(new byte[] { 0x00, 0x41, 0x05, 0x0b, 0x02, 0x07, 0x08 }, Section(new Element(5, 7, 8)));
        CollectionAssert.AreEqual(new byte[] { 0x01, 0x00, 0x02, 0x07, 0x08 }, Section(new Element { Mode = ElementMode.Passive, Elements = [7, 8] }));
        CollectionAssert.AreEqual(new byte[] { 0x02, 0x01, 0x41, 0x05, 0x0b, 0x00, 0x02, 0x07, 0x08 }, Section(new Element(5, 7, 8) { Index = 1 }));
        CollectionAssert.AreEqual(new byte[] { 0x03, 0x00, 0x01, 0x07 }, Section(new Element { Mode = ElementMode.Declarative, Elements = [7] }));

        // ref.func 7 is [0xd2, 7, end] and ref.null func is [0xd0, 0x70, end]; 0x70 alone is the type of the references.
        CollectionAssert.AreEqual(
            new byte[] { 0x04, 0x41, 0x05, 0x0b, 0x02, 0xd2, 0x07, 0x0b, 0xd0, 0x70, 0x0b },
            Section(new Element(5) { References = [7, null] }));
        CollectionAssert.AreEqual(
            new byte[] { 0x05, 0x70, 0x02, 0xd2, 0x07, 0x0b, 0xd0, 0x70, 0x0b },
            Section(new Element { Mode = ElementMode.Passive, References = [7, null] }));
        CollectionAssert.AreEqual(
            new byte[] { 0x06, 0x01, 0x41, 0x05, 0x0b, 0x70, 0x01, 0xd2, 0x07, 0x0b },
            Section(new Element(5) { Index = 1, References = [7] }));
        CollectionAssert.AreEqual(
            new byte[] { 0x07, 0x70, 0x01, 0xd2, 0x07, 0x0b },
            Section(new Element { Mode = ElementMode.Declarative, References = [7] }));
    }
}
