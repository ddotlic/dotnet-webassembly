using System;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace WebAssembly;

/// <summary>
/// Tests the <see cref="Module"/> class.
/// </summary>
[TestClass]
public class ModuleTests
{
    /// <summary>
    /// Tests the <see cref="Module.ReadFromBinary(Stream)"/> method.
    /// </summary>
    [TestMethod]
    public void Module_ReadFromBinaryStream()
    {
        Assert.AreEqual("input", Assert.ThrowsException<ArgumentNullException>(() => Module.ReadFromBinary((Stream)null!)).ParamName);

        using var sample = new MemoryStream();
        var utf8 = new UTF8Encoding(false, false);

        using (var writer = new BinaryWriter(sample, utf8, true))
        {
            writer.Write(0x6e736100); //Bad magic number.
        }
        sample.Position = 0;
        Assert.IsTrue(Assert.ThrowsException<ModuleLoadException>(() => Module.ReadFromBinary(sample)).Message.ToLowerInvariant().Contains("magic"));
        Assert.IsTrue(sample.CanSeek, "Stream was closed but should have been left open.");

        sample.Position = 0;
        using (var writer = new BinaryWriter(sample, utf8, true))
        {
            writer.Write(0x6d736100);
            //Missing version.
        }
        sample.Position = 0;
        Assert.IsInstanceOfType(Assert.ThrowsException<ModuleLoadException>(() => Module.ReadFromBinary(sample)).InnerException, typeof(EndOfStreamException));

        sample.Position = 0;
        using (var writer = new BinaryWriter(sample, utf8, true))
        {
            writer.Write(0x6d736100);
            writer.Write(0x0); //Bad version
        }
        sample.Position = 0;
        Assert.IsTrue(Assert.ThrowsException<ModuleLoadException>(() => Module.ReadFromBinary(sample)).Message.ToLowerInvariant().Contains("version"));

        sample.Position = 0;
        using (var writer = new BinaryWriter(sample, utf8, true))
        {
            //Shouldn't fail, this is the bare minimum WASM binary file.
            writer.Write(0x6d736100);
            writer.Write(0x1);
        }
        sample.Position = 0;
        Assert.IsNotNull(Module.ReadFromBinary(sample));

        sample.Position = 0;
        using (var writer = new BinaryWriter(sample, utf8, true))
        {
            //Shouldn't fail, this is the bare minimum WASM binary file.
            writer.Write(0x6d736100);
            writer.Write(0xd); //Pre-release version, binary format is otherwise identical to first release.
        }
        sample.Position = 0;
        Assert.IsNotNull(Module.ReadFromBinary(sample));
    }

    /// <summary>
    /// Ensures that <see cref="CustomSection"/>s are both written and readable.
    /// </summary>
    [TestMethod]
    public void Module_CustomSectionRoundTrip()
    {
        var content = BitConverter.DoubleToInt64Bits(Math.PI);
        var toWrite = new Module();
        toWrite.CustomSections.Add(new CustomSection
        {
            Content = BitConverter.GetBytes(content),
            Name = "Test",
        });

        Module toRead;
        using (var memory = new MemoryStream())
        {
            toWrite.WriteToBinary(memory);
            memory.Position = 0;

            toRead = Module.ReadFromBinary(memory);
        }

        Assert.IsNotNull(toRead);
        Assert.AreNotSame(toWrite, toRead);
        Assert.IsNotNull(toRead.CustomSections);
        Assert.AreEqual(1, toRead.CustomSections.Count);

        var custom = toRead.CustomSections[0];
        Assert.IsNotNull(custom);
        Assert.AreEqual("Test", custom.Name);
        Assert.IsNotNull(custom.Content);
        Assert.AreEqual(8, custom.Content.Count);
        Assert.AreEqual(content, BitConverter.ToInt64([.. custom.Content], 0));
    }

    /// <summary>
    /// Verifies that the import types (<see cref="ExternalKind.Function"/>, <see cref="ExternalKind.Table"/>, <see cref="ExternalKind.Memory"/>, and <see cref="ExternalKind.Global"/> are both written and readable.
    /// </summary>
    [TestMethod]
    public void Module_ImportRoundTrip()
    {
        var source = new Module
        {
            Imports =
            [
                    new Import.Function
                    {
                        Module = "A",
                        Field = "1",
                        TypeIndex = 2,
                    },
                    new Import.Table
                    {
                        Module = "B",
                        Field = "2",
                        Definition = new Table(1, 2),
                    },
                    new Import.Memory
                    {
                        Module = "C",
                        Field = "3",
                        Type = new Memory(4, 5),
                    },
                    new Import.Global
                    {
                        Module = "D",
                        Field = "4",
                    },
            ]
        };

        Module destination;
        using (var stream = new MemoryStream())
        {
            source.WriteToBinary(stream);
            stream.Position = 0;

            destination = Module.ReadFromBinary(stream);
        }

        Assert.IsNotNull(destination);
        Assert.AreNotSame(source, destination);
        Assert.IsNotNull(destination.Imports);
        var imports = destination.Imports;
        Assert.AreNotSame(source.Imports, imports);
        Assert.AreEqual(4, imports.Count);

        Assert.IsInstanceOfType(imports[0], typeof(Import.Function));
        {
            var function = (Import.Function)imports[0];
            Assert.AreEqual("A", function.Module);
            Assert.AreEqual("1", function.Field);
            Assert.AreEqual(2u, function.TypeIndex);
        }

        Assert.IsInstanceOfType(imports[1], typeof(Import.Table));
        {
            var table = (Import.Table)imports[1];
            Assert.AreEqual("B", table.Module);
            Assert.AreEqual("2", table.Field);
            Assert.IsNotNull(table.Definition);
            Assert.AreEqual(ElementType.FunctionReference, table.Definition!.ElementType);
            Assert.IsNotNull(table.Definition.ResizableLimits);
            Assert.AreEqual(1u, table.Definition.ResizableLimits.Minimum);
            Assert.AreEqual(2u, table.Definition.ResizableLimits.Maximum.GetValueOrDefault());
        }

        Assert.IsInstanceOfType(imports[2], typeof(Import.Memory));
        {
            var memory = (Import.Memory)imports[2];
            Assert.AreEqual("C", memory.Module);
            Assert.AreEqual("3", memory.Field);
            Assert.IsNotNull(memory.Type);
            Assert.IsNotNull(memory.Type!.ResizableLimits);
            Assert.AreEqual(4u, memory.Type.ResizableLimits.Minimum);
            Assert.AreEqual(5u, memory.Type.ResizableLimits.Maximum.GetValueOrDefault());
        }

        Assert.IsInstanceOfType(imports[3], typeof(Import.Global));
        {
            var global = (Import.Global)imports[3];
            Assert.AreEqual("D", global.Module);
            Assert.AreEqual("4", global.Field);
        }
    }

    /// <summary>
    /// Verifies that <see cref="Module.Types"/> contents are round-tripped correctly.
    /// </summary>
    [TestMethod]
    public void Module_TypeRoundTrip()
    {
        var source = new Module
        {
            Types =
            [
                    new WebAssemblyType
                    {
                        Parameters = [WebAssemblyValueType.Int32, WebAssemblyValueType.Float32],
                        Returns = [WebAssemblyValueType.Int64]
                    }
            ]
        }; ;

        Module destination;
        using (var stream = new MemoryStream())
        {
            source.WriteToBinary(stream);
            stream.Position = 0;

            destination = Module.ReadFromBinary(stream);
        }

        Assert.IsNotNull(destination.Types);
        Assert.AreNotSame(source.Types, destination.Types);
        Assert.AreEqual(1, destination.Types.Count);
        Assert.IsTrue(source.Types[0].Equals(destination.Types[0]));
    }

    /// <summary>
    /// Verifies that <see cref="Module.Codes"/> contents are round-tripped correctly.
    /// </summary>
    [TestMethod]
    public void Module_FunctionBodyRoundTrip()
    {
        var source = new Module
        {
            Codes =
            [
                    new FunctionBody
                    {
                        Locals =
                        [
                            new Local
                            {
                                Count  = 2,
                                Type = WebAssemblyValueType.Float64
                            }
                        ],
                        Code =
                        [
                            new Instructions.End()
                        ]
                    }
                ]
        };

        Module destination;
        using (var stream = new MemoryStream())
        {
            source.WriteToBinary(stream);
            stream.Position = 0;

            destination = Module.ReadFromBinary(stream);
        }

        Assert.IsNotNull(destination.Codes);
        Assert.AreNotSame(source.Codes, destination.Codes);
        TestUtility.AreEqual(source.Codes[0], destination.Codes[0]);
    }

    /// <summary>
    /// Verifies that the module writing process prevents an attempt to write an unreadable assembly that contains an instruction sequence that doesn't end with <see cref="OpCode.End"/>.
    /// </summary>
    [TestMethod]
    public void Module_InstructionSequenceMissingEndValidation()
    {
        Assert.ThrowsException<InvalidOperationException>(() => new Module { Globals = [new Global()] }.WriteToBinaryNoOutput());
        Assert.ThrowsException<InvalidOperationException>(() => new Module { Elements = [new Element()] }.WriteToBinaryNoOutput());
        Assert.ThrowsException<InvalidOperationException>(() => new Module { Codes = [new FunctionBody()] }.WriteToBinaryNoOutput());
        Assert.ThrowsException<InvalidOperationException>(() => new Module { Data = [new Data()] }.WriteToBinaryNoOutput());

        //A passive segment has no initializer expression, so there is nothing to terminate.
        new Module { Data = [new Data { IsPassive = true }] }.WriteToBinaryNoOutput();
    }

    /// <summary>
    /// Ensures that the data count section is written in front of the code section, which the order of the section
    /// identifiers does not suggest, and that it is read from there.
    /// </summary>
    [TestMethod]
    public void Module_DataCountRoundTrip()
    {
        static byte[] ToBinary(Module module)
        {
            using var memory = new MemoryStream();
            module.WriteToBinary(memory);
            return memory.ToArray();
        }

        static Module WithFunction(uint? dataCount)
        {
            var module = new Module { DataCount = dataCount };
            module.Types.Add(new WebAssemblyType());
            module.Functions.Add(new Function());
            module.Codes.Add(new FunctionBody(new Instructions.End()));
            return module;
        }

        Assert.IsNull(new Module().DataCount);
        Assert.IsNull(WithFunction(null).BinaryRoundTrip().DataCount);
        Assert.AreEqual(0u, WithFunction(0).BinaryRoundTrip().DataCount);
        Assert.AreEqual(300u, WithFunction(300).BinaryRoundTrip().DataCount);

        //Preamble (8 bytes), type section (6 bytes) and function section (4 bytes) come first.
        //Then [section 12, size, count] is followed by the code section: [section 10, size, count, body size, local count, end].
        var withoutCount = ToBinary(WithFunction(null));
        var withCount = ToBinary(WithFunction(300));
        CollectionAssert.AreEqual(new byte[] { 0x0a, 0x04, 0x01, 0x02, 0x00, 0x0b }, withoutCount[18..]);
        CollectionAssert.AreEqual(new byte[] { 0x0c, 0x02, 0xac, 0x02, 0x0a, 0x04, 0x01, 0x02, 0x00, 0x0b }, withCount[18..]);
        CollectionAssert.AreEqual(withoutCount[..18], withCount[..18]);

        //A custom section stays behind the data count section it followed.
        var custom = WithFunction(1);
        custom.CustomSections.Add(new CustomSection { Name = "Test", PrecedingSection = Section.DataCount });
        var read = custom.BinaryRoundTrip();
        Assert.AreEqual(1u, read.DataCount);
        Assert.AreEqual(Section.DataCount, read.CustomSections.Single().PrecedingSection);
        CollectionAssert.AreEqual(
            new byte[] { 0x0c, 0x01, 0x01, 0x00, 0x05, 0x04, (byte)'T', (byte)'e', (byte)'s', (byte)'t', 0x0a },
            ToBinary(custom)[18..29]);
    }

    /// <summary>
    /// Ensures that the data count section is only accepted where it belongs, between the element and code sections.
    /// </summary>
    [TestMethod]
    public void Module_DataCountSectionOrder()
    {
        static Module Read(params byte[] sections)
        {
            using var memory = new MemoryStream([0x00, 0x61, 0x73, 0x6d, 0x01, 0x00, 0x00, 0x00, .. sections]);
            return Module.ReadFromBinary(memory);
        }

        //Sections of [identifier, size, count], all with a count of zero apart from the data count.
        Assert.AreEqual(2u, Read(0x09, 0x01, 0x00, 0x0c, 0x01, 0x02, 0x0a, 0x01, 0x00, 0x0b, 0x01, 0x00).DataCount);
        Assert.AreEqual(2u, Read(0x0c, 0x01, 0x02).DataCount);

        //After the code section.
        Assert.ThrowsException<ModuleLoadException>(() => Read(0x0a, 0x01, 0x00, 0x0c, 0x01, 0x02));
        //After the data section.
        Assert.ThrowsException<ModuleLoadException>(() => Read(0x0b, 0x01, 0x00, 0x0c, 0x01, 0x02));
        //In front of the element section.
        Assert.ThrowsException<ModuleLoadException>(() => Read(0x0c, 0x01, 0x02, 0x09, 0x01, 0x00));
    }
}
