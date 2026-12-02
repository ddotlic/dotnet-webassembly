using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using WebAssembly.Instructions;
using WebAssembly.Runtime;
using WebAssembly.Runtime.Compilation;

namespace WebAssembly;

/// <summary>
/// Validates basic features of the <see cref="Compile"/> class.
/// </summary>
[TestClass]
public class CompilerTests
{
    /// <summary>
    /// Tests a compilation of an empty assembly.
    /// </summary>
    [TestMethod]
    public void Compile_Empty()
    {
        var module = new Module();
        module.ToInstance<object>();
    }

    /// <summary>
    /// Tests a compilation of an empty assembly compiled via <see cref="Module.Compile{TExports}"/>.
    /// </summary>
    [TestMethod]
    public void Compile_DirectFromModule()
    {
        new Module().Compile<object>();
    }

    /// <summary>
    /// Tests a compilation of an assembly that contains a single exported function that does nothing.
    /// </summary>
    [TestMethod]
    public void Compile_MinimalExportedFunction()
    {
        var module = new Module();
        module.Types.Add(new WebAssemblyType
        {
        });
        module.Functions.Add(new Function
        {
        });
        module.Exports.Add(new Export
        {
            Name = nameof(HelloWorldExports.Start)
        });
        module.Codes.Add(new FunctionBody
        {
            Code =
            [
                new End(),
            ],
        });

        var compiled = module.ToInstance<dynamic>();

        compiled.Exports.Start();
    }

    /// <summary>
    /// A test class for an exported immutable global.
    /// </summary>
    public abstract class ExportedReadonlyGlobal
    {
        /// <summary>
        /// The test global.
        /// </summary>
        public abstract int Test { get; }
    }

    /// <summary>
    /// Tests a compilation of an assembly that contains a single immutable exported global.
    /// </summary>
    [TestMethod]
    public void Compile_MinimalExportedImmutableGlobal()
    {
        var module = new Module();
        module.Globals.Add(new Global
        {
            ContentType = WebAssemblyValueType.Int32,
            IsMutable = false,
            InitializerExpression =
            [
                    new Int32Constant(5),
                    new End()
            ]
        });
        module.Exports.Add(new Export
        {
            Name = "Test",
            Kind = ExternalKind.Global,
        });

        var compiled = module.ToInstance<ExportedReadonlyGlobal>();

        Assert.AreEqual(5, compiled.Exports.Test);

        var native = compiled.Exports.GetType().GetProperty("Test")?.GetCustomAttribute<NativeExportAttribute>();
        Assert.IsNotNull(native);
        Assert.AreEqual(ExternalKind.Global, native!.Kind);
        Assert.AreEqual("Test", native.Name);
    }

    /// <summary>
    /// A test class for an exported mutable global.
    /// </summary>
    public abstract class ExportedMutableGlobal
    {
        /// <summary>
        /// The test global.
        /// </summary>
        public abstract int Test { get; set; }
    }

    /// <summary>
    /// Tests a compilation of an assembly that contains a single mutable exported global.
    /// </summary>
    [TestMethod]
    public void Compile_MinimalExportedMutableGlobal()
    {
        var module = new Module();
        module.Globals.Add(new Global
        {
            ContentType = WebAssemblyValueType.Int32,
            IsMutable = true,
            InitializerExpression =
            [
                    new Int32Constant(3),
                    new End()
            ]
        });
        module.Exports.Add(new Export
        {
            Name = "Test",
            Kind = ExternalKind.Global,
        });

        var compiled = module.ToInstance<ExportedMutableGlobal>();

        Assert.AreEqual(3, compiled.Exports.Test);
        Assert.AreNotEqual(4, compiled.Exports.Test);
        compiled.Exports.Test = 7;
        Assert.AreEqual(7, compiled.Exports.Test);
        Assert.AreNotEqual(4, compiled.Exports.Test);
        Assert.AreNotEqual(3, compiled.Exports.Test);
    }

    /// <summary>
    /// Tests a compilation of an assembly that contains a single internal function that does nothing.
    /// </summary>
    [TestMethod]
    public void Compile_MinimalInternalFunction()
    {
        var module = new Module();
        module.Types.Add(new WebAssemblyType
        {
        });
        module.Functions.Add(new Function
        {
        });
        module.Codes.Add(new FunctionBody
        {
            Code =
            [
                new End(),
            ],
        });

        var compiled = module.ToInstance<dynamic>();
    }

    /// <summary>
    /// Tests a very simple program with a single exported function that returns a number, executed dynamically.
    /// </summary>
    [TestMethod]
    public void Compile_HelloWorld_Dynamic()
    {
        var module = new Module();
        module.Types.Add(new WebAssemblyType
        {
            Returns =
            [
                    WebAssemblyValueType.Int32,
                ]
        });
        module.Functions.Add(new Function
        {
        });
        module.Exports.Add(new Export
        {
            Name = nameof(HelloWorldExports.Start)
        });
        module.Codes.Add(new FunctionBody
        {
            Code =
            [
                new Int32Constant { Value = 8 },
                new End(),
            ],
        });

        var compiled = module.ToInstance<dynamic>();

        var exports = compiled.Exports;
        Assert.AreEqual(8, exports.Start());
    }

    /// <summary>
    /// A simple test class.
    /// </summary>
    public abstract class HelloWorldExports
    {
        /// <summary>
        /// A simple test method.
        /// </summary>
        /// <returns>Should always return "3".</returns>
        public abstract int Start();
    }

    /// <summary>
    /// Tests a very simple program with a single exported function that returns a number, executed statically via <see cref="HelloWorldExports"/>.
    /// </summary>
    [TestMethod]
    public void Compile_HelloWorld_Static()
    {
        var module = new Module();
        module.Types.Add(new WebAssemblyType
        {
            Returns =
            [
                    WebAssemblyValueType.Int32,
                ]
        });
        module.Functions.Add(new Function
        {
        });
        module.Exports.Add(new Export
        {
            Name = nameof(HelloWorldExports.Start)
        });
        module.Codes.Add(new FunctionBody
        {
            Code =
            [
                new Int32Constant { Value = 3 },
                new End(),
            ],
        });

        var compiled = module.ToInstance<HelloWorldExports>();

        var exports = compiled.Exports;
        Assert.AreEqual(3, exports.Start());
    }

    /// <summary>
    /// Tests a very simple program with a read-only forward-only stream to ensure reliable streaming compilation.
    /// </summary>
    [TestMethod]
    public void Compile_Streaming()
    {
        var module = new Module();
        module.Types.Add(new WebAssemblyType
        {
            Returns =
            [
                    WebAssemblyValueType.Int32,
                ]
        });
        module.Functions.Add(new Function
        {
        });
        module.Exports.Add(new Export
        {
            Name = nameof(HelloWorldExports.Start)
        });
        module.Codes.Add(new FunctionBody
        {
            Code =
            [
                new Int32Constant { Value = 3 },
                new End(),
            ],
        });

        var compiled = module.ToInstance<HelloWorldExports>();

        var exports = compiled.Exports;
        Assert.AreEqual(3, exports.Start());
    }

    /// <summary>
    /// A simple test class.
    /// </summary>
    public abstract class HelloWorldExportsWithConstructor
    {
        internal int SetByConstructor;

        /// <summary>
        /// Creates a new <see cref="HelloWorldExportsWithConstructor"/> instance.
        /// </summary>
        protected HelloWorldExportsWithConstructor()
        {
            this.SetByConstructor = 5;
        }
    }

    /// <summary>
    /// Ensures that the parent class's constructor is called by the generated inheritor.
    /// </summary>
    [TestMethod]
    public void Compile_CallsParentConstructor()
    {
        var module = new Module();

        var compiled = module.ToInstance<HelloWorldExportsWithConstructor>();

        var exports = compiled.Exports;
        Assert.AreEqual(5, exports.SetByConstructor);
    }

    /// <summary>
    /// Tests the compiler when linear memory is used.
    /// </summary>
    [TestMethod]
    public void Compiler_Memory()
    {
        var module = new Module();
        module.Memories.Add(new Memory(1, 1));
        module.Exports.Add(new Export
        {
            Name = "Memory",
            Kind = ExternalKind.Memory,
        });

        var compiled = module.ToInstance<dynamic>();

        UnmanagedMemory linearMemory;
        using (compiled)
        {
            Assert.IsNotNull(compiled);
            var exports = compiled.Exports;
            Assert.IsNotNull(exports);
            linearMemory = exports.Memory;
            Assert.IsNotNull(linearMemory);
            Assert.AreNotEqual(IntPtr.Zero, linearMemory.Start);

            for (var i = 0; i < Memory.PageSize; i += 8)
                Assert.AreEqual(0, Marshal.ReadInt64(linearMemory.Start + 8));
        }

        Assert.AreEqual(IntPtr.Zero, linearMemory.Start);
    }

    /// <summary>
    /// Defends against regression of https://github.com/RyanLamansky/dotnet-webassembly/issues/4 , which revealed a bug in the local parser.
    /// </summary>
    [TestMethod]
    public void Compiler_GithubIssue4_Locals()
    {
        var module = new Module();
        module.Types.Add(new WebAssemblyType
        {
            Returns =
            [
                    WebAssemblyValueType.Int32,
                ]
        });
        module.Functions.Add(new Function
        {
        });
        module.Exports.Add(new Export
        {
            Name = "Test",
        });
        module.Codes.Add(new FunctionBody
        {
            Locals =
            [
                    new Local
                    {
                        Count = 1,
                        Type = WebAssemblyValueType.Int32,
                    }
                ],
            Code =
            [
                    new LocalGet(0),
                    new End(),
            ]
        });

        var compiled = module.ToInstance<dynamic>();

        Assert.AreEqual(0, (int)compiled.Exports.Test());
    }

    /// <summary>
    /// Tests the compiler when a custom section is used.
    /// </summary>
    [TestMethod]
    public void Compiler_CustomSection()
    {
        var module = new Module();
        module.CustomSections.Add(new CustomSection
        {
            Content = BitConverter.GetBytes(Math.PI),
            Name = "Test",
        });

        var compiled = module.ToInstance<dynamic>();

        Assert.IsNotNull(compiled);

        using (compiled)
        {
        }
    }

    /// <summary>
    /// Tests the compiler when a start section is used.
    /// </summary>
    [TestMethod]
    public void Compiler_StartSection()
    {
        var module = new Module();
        module.Memories.Add(new Memory(1, 1));

        module.Types.Add(new WebAssemblyType
        {
        });
        module.Types.Add(new WebAssemblyType
        {
            Returns =
            [
                    WebAssemblyValueType.Int32,
                ]
        });

        module.Functions.Add(new Function
        {
        });
        module.Functions.Add(new Function
        {
            Type = 1,
        });

        module.Codes.Add(new FunctionBody
        {
            Code =
            [
                    new Int32Constant(1),
                    new Int32Constant(2),
                    new Int32Store(),
                    new End(),
            ],
        });

        module.Codes.Add(new FunctionBody
        {
            Code =
            [
                    new Int32Constant(1),
                    new Int32Load(),
                    new End(),
            ],
        });

        module.Start = 0;

        module.Exports.Add(new Export
        {
            Index = 1,
            Name = "Test",
        });

        var compiled = module.ToInstance<dynamic>();

        Assert.IsNotNull(compiled);

        using (compiled)
        {
            Assert.AreEqual<int>(2, compiled.Exports.Test());
        }
    }

    /// <summary>
    /// Tests the compiler when a data section is used.
    /// </summary>
    [TestMethod]
    public void Compiler_Data()
    {
        var module = new Module();
        module.Memories.Add(new Memory(1, 1));
        module.Exports.Add(new Export
        {
            Name = "Memory",
            Kind = ExternalKind.Memory,
        });

        module.Data.Add(new Data
        {
            InitializerExpression =
            [
                    new Int32Constant(0),
                    new End(),
            ],
            RawData = [2],
        });

        var compiled = module.ToInstance<dynamic>();

        UnmanagedMemory linearMemory;
        using (compiled)
        {
            Assert.IsNotNull(compiled);
            var exports = compiled.Exports;
            Assert.IsNotNull(exports);
            linearMemory = exports.Memory;
            Assert.IsNotNull(linearMemory);
            Assert.AreNotEqual(IntPtr.Zero, linearMemory.Start);

            Assert.AreEqual(2, Marshal.ReadInt64(linearMemory.Start));
        }

        Assert.AreEqual(IntPtr.Zero, linearMemory.Start);
    }

    /// <summary>
    /// Tests the compiler when a data section is used with overlapping segments.
    /// </summary>
    [TestMethod]
    public void Compiler_DataOverlappedSegments()
    {
        var module = new Module();
        module.Memories.Add(new Memory(1, 1));
        module.Exports.Add(new Export
        {
            Name = "Memory",
            Kind = ExternalKind.Memory,
        });

        module.Data.Add(new Data
        {
            InitializerExpression =
            [
                    new Int32Constant(0),
                    new End(),
            ],
            RawData = [1, 2],
        });
        module.Data.Add(new Data
        {
            InitializerExpression =
             [
                    new Int32Constant(1),
                    new End(),
             ],
            RawData = [3, 4],
        });

        var compiled = module.ToInstance<dynamic>();

        UnmanagedMemory linearMemory;
        using (compiled)
        {
            Assert.IsNotNull(compiled);
            var exports = compiled.Exports;
            Assert.IsNotNull(exports);
            linearMemory = exports.Memory;
            Assert.IsNotNull(linearMemory);
            Assert.AreNotEqual(IntPtr.Zero, linearMemory.Start);

            Assert.AreEqual(0x040301, Marshal.ReadInt64(linearMemory.Start));
        }

        Assert.AreEqual(IntPtr.Zero, linearMemory.Start);
    }

    /// <summary>
    /// Tests the compiler when a data section is used with insufficient minimum memory.
    /// </summary>
    [TestMethod]
    public void Compiler_DataMemoryMinimumTooSmall()
    {
        var module = new Module();
        module.Memories.Add(new Memory(0, 1));
        module.Exports.Add(new Export
        {
            Name = "Memory",
            Kind = ExternalKind.Memory,
        });

        module.Data.Add(new Data
        {
            InitializerExpression =
            [
                    new Int32Constant(0),
                    new End(),
            ],
            RawData = [2],
        });

        var x = Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => module.ToInstance<dynamic>());
        // The check is made against the last byte the segment writes: the single byte at address 0.
        Assert.AreEqual(0u, x.Offset);
        Assert.AreEqual(1u, x.Length);
    }

    /// <summary>
    /// Verifies that memory can be imported and exported.
    /// </summary>
    [TestMethod]
    public void Compiler_MemoryImportExport()
    {
        var module = new Module();
        module.Imports.Add(new Import.Memory
        {
            Field = "Memory",
            Module = "Memory",
            Type = new Memory(0, 1)
        });
        module.Exports.Add(new Export
        {
            Name = "Memory",
            Kind = ExternalKind.Memory,
        });

        var memory = new UnmanagedMemory(0, 1);

        var roundMemory = module.ToInstance<dynamic>(new ImportDictionary {
                { "Memory", "Memory", new MemoryImport(() => memory) },
            }).Exports.Memory as UnmanagedMemory;
        Assert.IsNotNull(roundMemory);
        Assert.AreSame(memory, roundMemory);
    }

    /// <summary>
    /// Verifies that the memory one instance exports can be imported by another.
    /// </summary>
    [TestMethod]
    public void Compiler_MemoryExportLinksToImport()
    {
        var exporter = new Module();
        exporter.Memories.Add(new Memory(1, 1));
        exporter.Exports.Add(new Export("Shared", 0, ExternalKind.Memory));

        var importer = new Module();
        importer.Imports.Add(new Import.Memory("Exporter", "Shared", new Memory(1, 1)));
        importer.Exports.Add(new Export("Memory", 0, ExternalKind.Memory));

        using var exported = exporter.ToInstance<dynamic>();
        var imports = new ImportDictionary();
        imports.AddFromExports("Exporter", (object)exported.Exports);

        var shared = importer.ToInstance<dynamic>(imports).Exports.Memory as UnmanagedMemory;
        Assert.IsNotNull(shared);
        Assert.AreSame(exported.Exports.Shared as UnmanagedMemory, shared);
    }

    /// <summary>
    /// Verifies that an imported memory has to fit the limits its import declares.
    /// </summary>
    [TestMethod]
    public void Compiler_MemoryImportLimits()
    {
        static void Import(Memory declared, UnmanagedMemory provided)
        {
            var module = new Module();
            module.Imports.Add(new Import.Memory("Memory", "Memory", declared));
            module.ToInstance<dynamic>(new ImportDictionary {
                { "Memory", "Memory", new MemoryImport(() => provided) },
            }).Dispose();
        }

        using var memory = new UnmanagedMemory(2, 4);

        Import(new Memory(2, 4), memory);
        Import(new Memory(1, 5), memory);
        Import(new Memory(0, null), memory);

        Assert.ThrowsException<ImportException>(() => Import(new Memory(3, null), memory)); // Smaller than the minimum.
        Assert.ThrowsException<ImportException>(() => Import(new Memory(2, 3), memory)); // Can grow beyond the maximum.

        using var unlimited = new UnmanagedMemory(2, null);
        Import(new Memory(2, null), unlimited);
        Assert.ThrowsException<ImportException>(() => Import(new Memory(2, 3), unlimited));
    }

    /// <summary>
    /// Verifies that a data segment without content still has to start within the memory.
    /// </summary>
    [TestMethod]
    public void Compiler_DataEmptySegmentBeyondMemory()
    {
        static Module WithEmptySegment(uint offset)
        {
            var module = new Module();
            module.Memories.Add(new Memory(1, 1));
            module.Data.Add(new Data
            {
                InitializerExpression = [new Int32Constant((int)offset), new End()],
            });
            return module;
        }

        WithEmptySegment(0).ToInstance<dynamic>().Dispose();
        WithEmptySegment(Memory.PageSize).ToInstance<dynamic>().Dispose(); // The end of the memory, where writing nothing is fine.

        var x = Assert.ThrowsException<MemoryAccessOutOfRangeException>(() => WithEmptySegment(Memory.PageSize + 1).ToInstance<dynamic>());
        Assert.AreEqual(Memory.PageSize + 1, x.Offset);
        Assert.AreEqual(0u, x.Length);
    }

    /// <summary>
    /// Verifies that during compilation we read the number of globals
    /// exactly as defined in the global section, even when there is a
    /// global import.
    /// See https://github.com/RyanLamansky/dotnet-webassembly/issues/35
    /// </summary>
    [TestMethod]
    public void Compiler_ReadGlobalSectionWhenGlobalImport()
    {
        // Set up a module with a global import and a global
        var module = new Module();
        module.Imports.Add(new WebAssembly.Import.Global("mod", "field"));
        module.Globals.Add(new Global
        {
            ContentType = WebAssemblyValueType.Int32,
            IsMutable = false,
            InitializerExpression = new Instruction[] { new Int32Constant(1), new End() }.ToList()
        });
        module.Types.Add(new WebAssemblyType
        {
            Returns =
            [
                    WebAssemblyValueType.Int32,
                ],
        });
        module.Functions.Add(new Function { Type = 0 });
        module.Codes.Add(new FunctionBody
        {
            Code =
            [
                    new GlobalGet(0),
                    new GlobalGet(1),
                    new Int32Add(),
                    new End(),
            ],
        });
        module.Exports.Add(new Export
        {
            Kind = ExternalKind.Function,
            Index = 0,
            Name = "fn",
        });

        using var memoryStream = new MemoryStream();
        module.WriteToBinary(memoryStream);
        memoryStream.Seek(0L, SeekOrigin.Begin);

        var compilationResult = Compile.FromBinary<dynamic>(memoryStream);
        var result = compilationResult.Invoke(new Dictionary<string, IDictionary<string, RuntimeImport>>
            {
                { "mod", new Dictionary<string, RuntimeImport> { { "field", new GlobalImport(() => 2) } } },
            }).Exports.fn();
        Assert.AreEqual(3, result);
    }
}
