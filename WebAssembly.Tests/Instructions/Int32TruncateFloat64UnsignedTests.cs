using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace WebAssembly.Instructions;

/// <summary>
/// Tests the <see cref="Int32TruncateFloat64Unsigned"/> instruction.
/// </summary>
[TestClass]
public class Int32TruncateFloat64UnsignedTests
{
    /// <summary>
    /// Tests compilation and execution of the <see cref="Int32TruncateFloat64Unsigned"/> instruction.
    /// </summary>
    [TestMethod]
    public void Int32TruncateUnsignedFloat64_Compiled()
    {
        var exports = ConversionTestBase<double, int>.CreateInstance(
            new LocalGet(0),
            new Int32TruncateFloat64Unsigned(),
            new End());

        // 3000000000 only fits because the result is unsigned.
        foreach (var value in new[] { 0, 1.5, -0.5, 3000000000.0 })
            Assert.AreEqual((int)(uint)value, exports.Test(value));

        // Truncation gives -1, which no unsigned integer can hold; the specification requires a trap.
        Assert.ThrowsException<System.OverflowException>(() => exports.Test(-1.5));

        const double exceptional = 123445678901234.0;
        Assert.ThrowsException<System.OverflowException>(() => exports.Test(exceptional));
    }
}
