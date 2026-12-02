using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace WebAssembly.Instructions;

/// <summary>
/// Tests the <see cref="Int32TruncateFloat32Unsigned"/> instruction.
/// </summary>
[TestClass]
public class Int32TruncateFloat32UnsignedTests
{
    /// <summary>
    /// Tests compilation and execution of the <see cref="Int32TruncateFloat32Unsigned"/> instruction.
    /// </summary>
    [TestMethod]
    public void Int32TruncateUnsignedFloat32_Compiled()
    {
        var exports = ConversionTestBase<float, int>.CreateInstance(
            new LocalGet(0),
            new Int32TruncateFloat32Unsigned(),
            new End());

        // 3000000000 only fits because the result is unsigned.
        foreach (var value in new[] { 0, 1.5f, -0.5f, 3000000000f })
            Assert.AreEqual((int)(uint)value, exports.Test(value));

        // Truncation gives -1, which no unsigned integer can hold; the specification requires a trap.
        Assert.ThrowsException<System.OverflowException>(() => exports.Test(-1.5f));

        const float exceptional = 123445678901234f;
        Assert.ThrowsException<System.OverflowException>(() => exports.Test(exceptional));
    }
}
