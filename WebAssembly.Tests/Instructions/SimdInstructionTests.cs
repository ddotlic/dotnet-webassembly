using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace WebAssembly.Instructions;

/// <summary>
/// Tests aspects of <see cref="SimdInstruction"/> inheritors that the specification tests cannot reach, because those
/// only ever read and compile binaries: completeness of the instruction set and the binary writer.
/// </summary>
[TestClass]
public class SimdInstructionTests
{
    private static readonly Type[] SimdInstructionTypes =
        typeof(SimdInstruction)
        .GetTypeInfo()
        .Assembly
        .GetTypes()
        .Where(type => type.IsDescendantOf(typeof(SimdInstruction)) && type.IsAbstract == false && type.IsNested == false)
        .ToArray();

    private static SimdInstruction[] CreateAll() =>
        SimdInstructionTypes
        .Select(type => (SimdInstruction)type.GetConstructor(Type.EmptyTypes)!.Invoke(null))
        .OrderBy(instruction => (byte)instruction.SimdOpCode)
        .ToArray();

    private static Module WithBody(params Instruction[] code)
    {
        var module = new Module();
        module.Types.Add(new WebAssemblyType());
        module.Functions.Add(new Function());
        module.Codes.Add(new FunctionBody(code));
        return module;
    }

    /// <summary>
    /// Ensures that the opcodes are exactly those of the fixed-width SIMD specification: the single-byte range except
    /// for the values it leaves unassigned.
    /// </summary>
    [TestMethod]
    public void SimdInstruction_OpCodesMatchSpecification()
    {
        byte[] unassigned =
        [
            0x9a, 0xa2, 0xa5, 0xa6, 0xaf, 0xb0, 0xb2, 0xb3, 0xb4, 0xbb,
            0xc2, 0xc5, 0xc6, 0xcf, 0xd0, 0xd2, 0xd3, 0xd4, 0xe2, 0xee,
        ];

        var expected = Enumerable.Range(0, 256).Select(value => (byte)value).Except(unassigned).ToArray();
        var actual = Enum.GetValues<SimdOpCode>().Select(opCode => (byte)opCode).Order().ToArray();

        Assert.AreEqual(
            "",
            string.Join(", ", expected.Except(actual).Select(value => $"0x{value:x2}")),
            "SIMD opcodes of the specification that are not defined found.");
        Assert.AreEqual(
            "",
            string.Join(", ", actual.Except(expected).Select(value => $"0x{value:x2}")),
            "SIMD opcodes that are not in the specification found.");
        Assert.AreEqual(236, actual.Length);
    }

    /// <summary>
    /// Ensures that every <see cref="SimdOpCode"/> has exactly one instruction.
    /// </summary>
    [TestMethod]
    public void SimdInstruction_EveryOpCodeHasInstruction()
    {
        var implemented = CreateAll().Select(instruction => instruction.SimdOpCode).ToArray();

        Assert.AreEqual(
            "",
            string.Join(", ", Enum.GetValues<SimdOpCode>().Except(implemented)),
            "SIMD opcodes with no matching instruction found.");
        Assert.AreEqual(implemented.Length, implemented.Distinct().Count(), "SIMD opcodes with more than one instruction found.");
    }

    /// <summary>
    /// Ensures that the opcode is written in its variable-length encoding: values of 0x80 and above take two bytes.
    /// </summary>
    [TestMethod]
    public void SimdInstruction_OpCodeIsWrittenAsLeb128()
    {
        Assert.AreEqual(0x80, (int)SimdOpCode.Int16X8Abs);

        using var memory = new MemoryStream();
        WithBody(new Int16X8Abs(), new End()).WriteToBinary(memory);
        var written = memory.ToArray();

        // Body: [size, local count, prefix, opcode low 7 bits with continuation, opcode remaining bits, end].
        CollectionAssert.AreEqual(new byte[] { 0x05, 0x00, 0xfd, 0x80, 0x01, 0x0b }, written[^6..]);
    }

    /// <summary>
    /// Ensures that every SIMD instruction is read back as written, without anything spurious in between.
    /// </summary>
    [TestMethod]
    public void SimdInstruction_BinaryRoundTrip()
    {
        var instructions = CreateAll();

        // Give the immediates values that a variable-length encoding would write differently from a raw byte.
        foreach (var instruction in instructions)
        {
            switch (instruction)
            {
                case Vec128Lane lane:
                    lane.LaneIndex = 0xc8;
                    break;
                case Int8X16Shuffle shuffle:
                    for (var i = 0; i < shuffle.Control.Length; i++)
                        shuffle.Control[i] = (byte)(0xf0 + i);
                    break;
                case SimdMemoryLaneInstruction memoryLane:
                    memoryLane.Offset = 0x1234;
                    memoryLane.LaneIndex = 0xc8;
                    break;
                case SimdMemoryImmediateInstruction memory:
                    memory.Offset = 0x1234;
                    memory.Flags = MemoryImmediateInstruction.Options.Align2;
                    break;
            }
        }

        var written = instructions.Cast<Instruction>().Append(new End()).ToArray();
        var read = WithBody(written).BinaryRoundTrip().Codes[0].Code;

        Assert.AreEqual(
            string.Join(" ", written.Select(instruction => instruction.ToString())),
            string.Join(" ", read.Select(instruction => instruction.ToString())));
        Assert.IsTrue(written.SequenceEqual(read), "Instructions do not equal the ones written.");

        var shuffleRead = read.OfType<Int8X16Shuffle>().Single();
        Assert.AreEqual(0xff, shuffleRead.Control[15]);
        Assert.AreEqual(0xc8, read.OfType<Int8X16ExtractLaneU>().Single().LaneIndex);
    }

    /// <summary>
    /// Ensures that shuffles with different lane selections are not considered equal.
    /// </summary>
    [TestMethod]
    public void SimdInstruction_ShuffleEqualityIncludesControl()
    {
        var a = new Int8X16Shuffle();
        var b = new Int8X16Shuffle();
        Assert.AreEqual(a, b);
        Assert.AreEqual(a.GetHashCode(), b.GetHashCode());

        b.Control[3] = 17;
        Assert.AreNotEqual(a, b);
    }
}
