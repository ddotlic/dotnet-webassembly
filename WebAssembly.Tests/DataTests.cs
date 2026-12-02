using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;
using System.Linq;

namespace WebAssembly;

/// <summary>
/// Tests the <see cref="Data"/> class for proper behaviors.
/// </summary>
[TestClass]
public class DataTests
{
    /// <summary>
    /// Ensures that <see cref="Data"/> instances have full mutability when read from a file.
    /// </summary>
    [TestMethod]
    public void Data_MutabilityFromBinaryFile()
    {
        var module = new Module
        {
            Data =
            [
                    new Data
                    {
                        InitializerExpression =
                        [
                            new Instructions.Int32Constant(0),
                            new Instructions.End(),
                        ],
                    },
                ],
        }.BinaryRoundTrip();

        Assert.IsNotNull(module.Data);
        Assert.AreEqual(1, module.Data.Count);

        var data = module.Data[0];
        Assert.IsNotNull(data);

        var initializerExpression = data.InitializerExpression;
        Assert.IsNotNull(initializerExpression);
        Assert.AreEqual(2, initializerExpression.Count);

        //Testing mutability here.
        initializerExpression.Clear();
        initializerExpression.Add(new Instructions.Int32Constant(0));
    }

    /// <summary>
    /// Ensures that a passive segment, which has neither a memory nor an offset, is written as one and read back as written.
    /// </summary>
    [TestMethod]
    public void Data_PassiveBinaryRoundTrip()
    {
        var written = new Module
        {
            Data =
            [
                new Data
                {
                    IsPassive = true,
                    RawData = [1, 2, 3],
                },
                new Data
                {
                    Index = 1,
                    InitializerExpression =
                    [
                        new Instructions.Int32Constant(4),
                        new Instructions.End(),
                    ],
                    RawData = [5],
                },
                new Data
                {
                    IsPassive = true,
                },
            ],
        };

        using var memory = new MemoryStream();
        written.WriteToBinary(memory);

        //After the 8 bytes of the preamble: [section 11, size, count], then for each segment its kind and what the kind
        //calls for.  Only the active one, of kind 2, has a memory index and an offset in front of its bytes.
        CollectionAssert.AreEqual(
            new byte[]
            {
                0x0b, 0x0f, 0x03,
                0x01, 0x03, 0x01, 0x02, 0x03,
                0x02, 0x01, 0x41, 0x04, 0x0b, 0x01, 0x05,
                0x01, 0x00,
            },
            memory.ToArray()[8..]);

        var read = written.BinaryRoundTrip().Data;
        Assert.AreEqual(3, read.Count);

        Assert.IsTrue(read[0].IsPassive);
        Assert.AreEqual(0u, read[0].Index);
        Assert.AreEqual(0, read[0].InitializerExpression.Count);
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, read[0].RawData.ToArray());

        Assert.IsFalse(read[1].IsPassive);
        Assert.AreEqual(1u, read[1].Index);
        Assert.AreEqual(2, read[1].InitializerExpression.Count);
        CollectionAssert.AreEqual(new byte[] { 5 }, read[1].RawData.ToArray());

        Assert.IsTrue(read[2].IsPassive);
        Assert.AreEqual(0, read[2].RawData.Count);

        //What a passive segment has no use for is not written, whatever it is set to.
        var ignored = new Module
        {
            Data =
            [
                new Data
                {
                    IsPassive = true,
                    Index = 7,
                    InitializerExpression = [new Instructions.Int32Constant(4)],
                    RawData = [9],
                },
            ],
        }.BinaryRoundTrip().Data.Single();
        Assert.IsTrue(ignored.IsPassive);
        Assert.AreEqual(0u, ignored.Index);
        Assert.AreEqual(0, ignored.InitializerExpression.Count);
        CollectionAssert.AreEqual(new byte[] { 9 }, ignored.RawData.ToArray());
    }

    /// <summary>
    /// Ensures that a segment kind that the specification does not define is rejected.
    /// </summary>
    [TestMethod]
    public void Data_UnknownKind()
    {
        //Preamble, then [section 11, size, count, kind 3, length 0].
        using var memory = new MemoryStream([0x00, 0x61, 0x73, 0x6d, 0x01, 0x00, 0x00, 0x00, 0x0b, 0x03, 0x01, 0x03, 0x00]);
        Assert.ThrowsException<ModuleLoadException>(() => Module.ReadFromBinary(memory));
    }
}
