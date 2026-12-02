using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace WebAssembly.Instructions;

/// <summary>
/// Tests the <see cref="Int64TruncateFloat32Unsigned"/> instruction.
/// </summary>
[TestClass]
public class Int64TruncateFloat32UnsignedTests
{
    /// <summary>
    /// Tests compilation and execution of the <see cref="Int64TruncateFloat32Unsigned"/> instruction.
    /// </summary>
    [TestMethod]
    public void Int64TruncateUnsignedFloat32_Compiled()
    {
        var exports = ConversionTestBase<float, long>.CreateInstance(
            new LocalGet(0),
            new Int64TruncateFloat32Unsigned(),
            new End());

        // 1E+19 only fits because the result is unsigned.
        foreach (var value in new[] { 0, 1.5f, -0.5f, 123445678901234f, 1E+19f })
            Assert.AreEqual((long)(ulong)value, exports.Test(value));

        // Truncation gives -1, which no unsigned integer can hold; the specification requires a trap.
        Assert.ThrowsException<System.OverflowException>(() => exports.Test(-1.5f));

        const float exceptional = 1234456789012345678901234567890f;
        Assert.ThrowsException<System.OverflowException>(() => exports.Test(exceptional));
    }
}
