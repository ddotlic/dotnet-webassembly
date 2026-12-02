using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace WebAssembly.Runtime;

/// <summary>
/// Runs the official specification's tests.
/// </summary>
[TestClass]
public partial class SpecTests
{
    /// <summary>
    /// .NET 5 changed something about floating point processing that causes some spec tests to fail.
    /// </summary>
    static readonly bool IsNet5OrHigher = Environment.Version.Major >= 5;

    /// <summary>
    /// Scenarios that cannot run in the tests generated from the WAST files (the SIMD, multi-memory and bulk memory ones), keyed by file name.
    /// The generated test methods look their skips up here because they have no hand-written body to hold them.
    /// </summary>
    static readonly Dictionary<string, Func<uint, bool>> generatedTestSkips = new()
    {
        // The last module, and the assertion on it, need the garbage collection proposal: array types and ref.eq.
        { "bulk-memory_table_init", line => line is 2272 or 2286 },
    };

    static Func<uint, bool>? GetGeneratedTestSkips(string name) => generatedTestSkips.GetValueOrDefault(name);

    /// <summary>
    /// Runs the address tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_address()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "address"), "address.json");
    }

    /// <summary>
    /// Runs the align tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_align()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "align"), "align.json");
    }

    /// <summary>
    /// Runs the binary tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_binary()
    {
        // These modules give memory.grow (143 to 221) and memory.size (241 to 315) something other than a single zero
        // byte after the opcode.  That byte was reserved when this file was written, hence "zero flag expected", but the
        // multi-memory proposal turned it into a LEB128 memory index: a padded zero is now a valid module, and an index
        // of 1 names a memory that does not exist, which is an invalid module rather than a malformed one.
        // The same goes for the byte after the type of call_indirect (50), which became a table index.
        var skips = new HashSet<uint> { 50, 143, 163, 183, 202, 221, 241, 260, 279, 297, 315 };
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "binary"), "binary.json", skips.Contains);
    }

    /// <summary>
    /// Runs the binary-leb128 tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_binary_leb128()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "binary-leb128"), "binary-leb128.json");
    }

    /// <summary>
    /// Runs the block tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_block()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "block"), "block.json");
    }

    /// <summary>
    /// Runs the br tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_br()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "br"), "br.json");
    }

    /// <summary>
    /// Runs the br_if tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_br_if()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "br_if"), "br_if.json");
    }

    /// <summary>
    /// Runs the br_table tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_br_table()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "br_table"), "br_table.json");
    }

    /// <summary>
    /// Runs the break-drop tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_break_drop()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "break-drop"), "break-drop.json");
    }

    /// <summary>
    /// Runs the call tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_call()
    {
        var skips = new HashSet<uint>
            {
                272, // Infinite loop
                273, // Infinite loop
            };
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "call"), "call.json", skips.Contains);
    }

    /// <summary>
    /// Runs the call_indirect tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_call_indirect()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "call_indirect"), "call_indirect.json",
            line =>
            line == 556 || // Infinite loop
            line == 557 // Infinite loop
        );
    }

    /// <summary>
    /// Runs the const tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_const()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "const"), "const.json");
    }

    /// <summary>
    /// Runs the conversions tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_conversions()
    {
        var skips = new HashSet<uint>();
        if (!Environment.Is64BitProcess) // 32-bit JIT operates differently as of .NET Core 3.1.
            skips.UnionWith([454, 455, 470, 471]);
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "conversions"), "conversions.json", skips.Count == 0 ? null : skips.Contains);
    }

    /// <summary>
    /// Runs the custom tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_custom()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "custom"), "custom.json");
    }

    /// <summary>
    /// Runs the data tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_data()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "data"), "data.json");
    }

    /// <summary>
    /// Runs the elem tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_elem()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "elem"), "elem.json");
    }

    /// <summary>
    /// Runs the endianness tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_endianness()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "endianness"), "endianness.json");
    }

    /// <summary>
    /// Runs the exports tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_exports()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "exports"), "exports.json");
    }

    /// <summary>
    /// Runs the f32 tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_f32()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "f32"), "f32.json");
    }

    /// <summary>
    /// Runs the f32_bitwise tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_f32_bitwise()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "f32_bitwise"), "f32_bitwise.json");
    }

    /// <summary>
    /// Runs the f32_cmp tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_f32_cmp()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "f32_cmp"), "f32_cmp.json");
    }

    /// <summary>
    /// Runs the f64 tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_f64()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "f64"), "f64.json");
    }

    /// <summary>
    /// Runs the f64_bitwise tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_f64_bitwise()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "f64_bitwise"), "f64_bitwise.json");
    }

    /// <summary>
    /// Runs the f64_cmp tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_f64_cmp()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "f64_cmp"), "f64_cmp.json");
    }

    /// <summary>
    /// Runs the fac tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_fac()
    {
        var skips = new HashSet<uint>
            {
                89, // Infinite loop
            };
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "fac"), "fac.json", skips.Contains);
    }

    /// <summary>
    /// Runs the float_exprs tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_float_exprs()
    {
        var skips = new HashSet<uint>();

        if (IsNet5OrHigher)
        {
            skips.Add(2351);
            skips.Add(2357);
            
            // Found starting in .NET 8.
            skips.Add(2353);
            skips.Add(2359);
            
            // TODO: Found starting in .NET 9, check what this is about.
            skips.Add(2349);
            skips.Add(2355);
            skips.Add(2361);

            // Found starting in .NET 11: the JIT folds "x * -1.0" into a negation, which leaves a signaling NaN unquieted.
            skips.Add(2352);
            skips.Add(2358);
        }

        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "float_exprs"), "float_exprs.json", skips.Contains);
    }

    /// <summary>
    /// Runs the float_literals tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_float_literals()
    {
        var skips = new HashSet<uint>();
        if (!Environment.Is64BitProcess)
        {
            skips.UnionWith(
            [
                    141, // Not equal: 9219994337134247936 and 9222246136947933184
                    143, // Not equal: 9218888453225749180 and 9221140253039434428
                    144, // Not equal: 9219717281780008969 and 9221969081593694217
                    145, // Not equal: -3751748707474619 and -1499948893789371
            ]);
        }
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "float_literals"), "float_literals.json", skips.Count == 0 ? null : skips.Contains);
    }

    /// <summary>
    /// Runs the float_memory tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_float_memory()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "float_memory"), "float_memory.json");
    }

    /// <summary>
    /// Runs the float_misc tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_float_misc()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "float_misc"), "float_misc.json");
    }

    /// <summary>
    /// Runs the forward tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_forward()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "forward"), "forward.json");
    }

    /// <summary>
    /// Runs the func tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_func()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "func"), "func.json");
    }

    /// <summary>
    /// Runs the func_ptrs tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_func_ptrs()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "func_ptrs"), "func_ptrs.json");
    }

    /// <summary>
    /// Runs the globals tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_globals()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "globals"), "globals.json");
    }

#pragma warning disable CS1591 // Missing XML comment for publicly visible type or member
#pragma warning disable IDE1006 // Naming Styles -- Must match expectations of the target WASM.
    public abstract class IntegerMath<T>
    {
        public abstract T add(T x, T y);
        public abstract T sub(T x, T y);
        public abstract T mul(T x, T y);
        public abstract T div_s(T x, T y);
        public abstract T div_u(T x, T y);
        public abstract T rem_s(T x, T y);
        public abstract T rem_u(T x, T y);
        public abstract T and(T x, T y);
        public abstract T or(T x, T y);
        public abstract T xor(T x, T y);
        public abstract T shl(T x, T y);
        public abstract T shr_s(T x, T y);
        public abstract T shr_u(T x, T y);
        public abstract T rotl(T x, T y);
        public abstract T clz(T x);
        public abstract T ctz(T x);
        public abstract T popcnt(T x);
        public abstract int eqz(T x);
        public abstract int eq(T x, T y);
        public abstract int ne(T x, T y);
        public abstract int lt_s(T x, T y);
        public abstract int lt_u(T x, T y);
        public abstract int le_s(T x, T y);
        public abstract int le_u(T x, T y);
        public abstract int gt_s(T x, T y);
        public abstract int gt_u(T x, T y);
        public abstract int ge_s(T x, T y);
        public abstract int ge_u(T x, T y);
    }
#pragma warning restore

    /// <summary>
    /// Runs the i32 tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_i32()
    {
        SpecTestRunner.Run<IntegerMath<int>>(Path.Combine("Runtime", "SpecTestData", "i32"), "i32.json");
    }

    /// <summary>
    /// Runs the i64 tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_i64()
    {
        SpecTestRunner.Run<IntegerMath<long>>(Path.Combine("Runtime", "SpecTestData", "i64"), "i64.json");
    }

    /// <summary>
    /// Runs the if tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_if()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "if"), "if.json");
    }

    /// <summary>
    /// Runs the imports tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_imports()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "imports"), "imports.json");
    }

    /// <summary>
    /// Runs the int_exprs tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_int_exprs()
    {
        HashSet<uint>? skips = null;
        if (!Environment.Is64BitProcess)
        {
            skips = new HashSet<uint>
                {
                    58, 59, 77, 78,
                };
        }
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "int_exprs"), "int_exprs.json", skips != null ? (Func<uint, bool>)skips.Contains : null);
    }

    /// <summary>
    /// Runs the int_literals tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_int_literals()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "int_literals"), "int_literals.json");
    }

    /// <summary>
    /// Runs the labels tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_labels()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "labels"), "labels.json");
    }

    /// <summary>
    /// Runs the left-to-right tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_left_to_right()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "left-to-right"), "left-to-right.json");
    }

    /// <summary>
    /// Runs the linking tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_linking()
    {
        // Each of these follows a module that fails to instantiate because one of its segments does not fit, and expects
        // the segments before that one to have left no trace (236 and 248 in a table, 342 and 354 in a memory).  Since the
        // bulk memory proposal they are written, which bulk-memory_bulk and multi-memory_linking3 check.
        var skips = new HashSet<uint> { 236, 248, 342, 354 };
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "linking"), "linking.json", skips.Contains);
    }

    /// <summary>
    /// Runs the load tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_load()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "load"), "load.json");
    }

    /// <summary>
    /// Runs the local_get tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_local_get()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "local_get"), "local_get.json");
    }

    /// <summary>
    /// Runs the local_set tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_local_set()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "local_set"), "local_set.json");
    }

    /// <summary>
    /// Runs the local_tee tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_local_tee()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "local_tee"), "local_tee.json");
    }

    /// <summary>
    /// Runs the loop tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_loop()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "loop"), "loop.json");
    }

    /// <summary>
    /// Runs the memory tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_memory()
    {
        var skip = new HashSet<uint>();
        if (!Environment.Is64BitProcess)
            skip.UnionWith(Enumerable.Range(187, 26).Select(i => (uint)i)); // Common Language Runtime detected an invalid program.
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "memory"), "memory.json", skip.Count == 0 ? null : skip.Contains);
    }

    /// <summary>
    /// Runs the memory_grow tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_memory_grow()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "memory_grow"), "memory_grow.json");
    }

    /// <summary>
    /// Runs the memory_redundancy tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_memory_redundancy()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "memory_redundancy"), "memory_redundancy.json");
    }

    /// <summary>
    /// Runs the memory_size tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_memory_size()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "memory_size"), "memory_size.json");
    }

    /// <summary>
    /// Runs the names tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_names()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "names"), "names.json");
    }

    /// <summary>
    /// Runs the nop tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_nop()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "nop"), "nop.json");
    }

    /// <summary>
    /// Runs the return tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_return()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "return"), "return.json");
    }

    /// <summary>
    /// Runs the select tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_select()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "select"), "select.json");
    }
    
    /// <summary>
    /// Runs the skip-stack-guard-page tests.
    /// </summary>
    [TestMethod]
    [Ignore("Causes CLR malfunction.")]
    public void SpecTest_skip_stack_guard_page()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "skip-stack-guard-page"), "skip-stack-guard-page.json");
    }

    /// <summary>
    /// Runs the stack tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_stack()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "stack"), "stack.json");
    }

    /// <summary>
    /// Runs the store tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_store()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "store"), "store.json");
    }

    /// <summary>
    /// Runs the switch tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_switch()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "switch"), "switch.json");
    }

    /// <summary>
    /// Runs the traps tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_traps()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "traps"), "traps.json");
    }

    /// <summary>
    /// Runs the type tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_type()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "type"), "type.json");
    }

    /// <summary>
    /// Runs the unreachable tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_unreachable()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "unreachable"), "unreachable.json");
    }

    /// <summary>
    /// Runs the unreached-invalid tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_unreached_invalid()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "unreached-invalid"), "unreached-invalid.json");
    }

    /// <summary>
    /// Runs the unwind tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_unwind()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "unwind"), "unwind.json");
    }

    /// <summary>
    /// Runs the utf8-custom-section-id tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_utf8_custom_section_id()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "utf8-custom-section-id"), "utf8-custom-section-id.json");
    }

    /// <summary>
    /// Runs the utf8-import-field tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_utf8_import_field()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "utf8-import-field"), "utf8-import-field.json");
    }

    /// <summary>
    /// Runs the utf8-import-module tests.
    /// </summary>
    [TestMethod]
    public void SpecTest_utf8_import_module()
    {
        SpecTestRunner.Run(Path.Combine("Runtime", "SpecTestData", "utf8-import-module"), "utf8-import-module.json");
    }
}
