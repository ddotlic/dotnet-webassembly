using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace WebAssembly.Instructions;

/// <summary>
/// Tests the <see cref="Int64TruncateFloat64Unsigned"/> instruction.
/// </summary>
[TestClass]
public class Int64TruncateFloat64UnsignedTests
{
    /// <summary>
    /// Tests compilation and execution of the <see cref="Int64TruncateFloat64Unsigned"/> instruction.
    /// </summary>
    [TestMethod]
    public void Int64TruncateUnsignedFloat64_Compiled()
    {
        var exports = ConversionTestBase<double, long>.CreateInstance(
            new LocalGet(0),
            new Int64TruncateFloat64Unsigned(),
            new End());

        // 1E+19 only fits because the result is unsigned.
        foreach (var value in new[] { 0, 1.5, -0.5, 123445678901234.0, 1E+19 })
            Assert.AreEqual((long)(ulong)value, exports.Test(value));

        // Truncation gives -1, which no unsigned integer can hold; the specification requires a trap.
        Assert.ThrowsException<System.OverflowException>(() => exports.Test(-1.5));

        const double exceptional = 1234456789012345678901234567890.0;
        Assert.ThrowsException<System.OverflowException>(() => exports.Test(exceptional));
    }
}
