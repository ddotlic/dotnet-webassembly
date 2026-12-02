using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.ExceptionServices;
using WebAssembly.Runtime.Compilation;

namespace WebAssembly.Runtime;

/// <summary>
/// Creates a new instance of a compiled WebAssembly module.
/// </summary>
/// <typeparam name="TExports">The type of the exports object.</typeparam>
/// <param name="imports">Run-time imports.</param>
/// <returns>The instance.</returns>
/// <exception cref="ArgumentNullException"><paramref name="imports" /> cannot be null.</exception>
public delegate Instance<TExports> InstanceCreator<TExports>(IDictionary<string, IDictionary<string, RuntimeImport>> imports) where TExports : class;

/// <summary>
/// Provides compilation functionality.  Use <see cref="Module"/> for robust inspection and modification capability.
/// </summary>
public static class Compile
{
    /// <summary>
    /// Uses streaming compilation to create an executable <see cref="Instance{TExports}"/> from a binary WebAssembly source.
    /// </summary>
    /// <param name="path">The path to the file that contains a WebAssembly binary stream.</param>
    /// <returns>The module.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> cannot be null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="path"/> is an empty string (""), contains only white space, or contains one or more invalid characters; or,
    /// <paramref name="path"/> refers to a non-file device, such as "con:", "com1:", "lpt1:", etc. in an NTFS environment.
    /// </exception>
    /// <exception cref="NotSupportedException"><paramref name="path"/> refers to a non-file device, such as "con:", "com1:", "lpt1:", etc. in a non-NTFS environment.</exception>
    /// <exception cref="FileNotFoundException">The file indicated by <paramref name="path"/> could not be found.</exception>
    /// <exception cref="DirectoryNotFoundException">The specified <paramref name="path"/> is invalid, such as being on an unmapped drive.</exception>
    /// <exception cref="PathTooLongException">
    /// The specified path, file name, or both exceed the system-defined maximum length.
    /// For example, on Windows-based platforms, paths must be less than 248 characters, and file names must be less than 260 characters.</exception>
    /// <exception cref="ModuleLoadException">An error was encountered while reading the WebAssembly file.</exception>
    public static InstanceCreator<TExports> FromBinary<TExports>(string path)
    where TExports : class
    {
        return FromBinary<TExports>(path, new CompilerConfiguration());
    }

    /// <summary>
    /// Uses streaming compilation to create an executable <see cref="Instance{TExports}"/> from a binary WebAssembly source.
    /// </summary>
    /// <param name="path">The path to the file that contains a WebAssembly binary stream.</param>
    /// <param name="configuration">Configures the compiler.</param>
    /// <returns>The module.</returns>
    /// <exception cref="ArgumentNullException">No parameters can be null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="path"/> is an empty string (""), contains only white space, or contains one or more invalid characters; or,
    /// <paramref name="path"/> refers to a non-file device, such as "con:", "com1:", "lpt1:", etc. in an NTFS environment.
    /// </exception>
    /// <exception cref="NotSupportedException"><paramref name="path"/> refers to a non-file device, such as "con:", "com1:", "lpt1:", etc. in a non-NTFS environment.</exception>
    /// <exception cref="FileNotFoundException">The file indicated by <paramref name="path"/> could not be found.</exception>
    /// <exception cref="DirectoryNotFoundException">The specified <paramref name="path"/> is invalid, such as being on an unmapped drive.</exception>
    /// <exception cref="PathTooLongException">
    /// The specified path, file name, or both exceed the system-defined maximum length.
    /// For example, on Windows-based platforms, paths must be less than 248 characters, and file names must be less than 260 characters.</exception>
    /// <exception cref="ModuleLoadException">An error was encountered while reading the WebAssembly file.</exception>
    public static InstanceCreator<TExports> FromBinary<TExports>(string path, CompilerConfiguration configuration)
    where TExports : class
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4 * 1024, FileOptions.SequentialScan);
        return FromBinary<TExports>(stream, configuration);
    }

    /// <summary>
    /// Uses streaming compilation to create an executable <see cref="Instance{TExports}"/> from a binary WebAssembly source.
    /// </summary>
    /// <param name="input">The source of data.  The stream is left open after reading is complete.</param>
    /// <returns>A function that creates instances on demand.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> cannot be null.</exception>
    public static InstanceCreator<TExports> FromBinary<TExports>(Stream input)
    where TExports : class
    {
        return FromBinary<TExports>(input, new CompilerConfiguration());
    }

    /// <summary>
    /// Uses streaming compilation to create an executable <see cref="Instance{TExports}"/> from a binary WebAssembly source.
    /// </summary>
    /// <param name="input">The source of data.  The stream is left open after reading is complete.</param>
    /// <param name="configuration">Configures the compiler.</param>
    /// <returns>A function that creates instances on demand.</returns>
    /// <exception cref="ArgumentNullException">No parameters can be null.</exception>
    public static InstanceCreator<TExports> FromBinary<TExports>(Stream input, CompilerConfiguration configuration)
    where TExports : class
    {
        var exportInfo = typeof(TExports).GetTypeInfo();
        if (!exportInfo.IsPublic && !exportInfo.IsNestedPublic)
            throw new CompilerException($"Export type {exportInfo.FullName} must be public so that the compiler can inherit it.");

        ConstructorInfo constructor;
        using (var reader = new Reader(input))
        {
            try
            {
                constructor = FromBinary(
                    reader,
                    configuration,
                    typeof(Instance<TExports>),
                    typeof(TExports)
                    );
            }
            catch (OverflowException x)
#if DEBUG
                when (!System.Diagnostics.Debugger.IsAttached)
#endif
            {
                throw new ModuleLoadException("Overflow encountered.", reader.Offset, x);
            }
            catch (EndOfStreamException x)
#if DEBUG
                when (!System.Diagnostics.Debugger.IsAttached)
#endif
            {
                throw new ModuleLoadException("Stream ended unexpectedly.", reader.Offset, x);
            }
            catch (Exception x) when (
            x is not CompilerException
            && x is not ModuleLoadException
#if DEBUG
                && !System.Diagnostics.Debugger.IsAttached
#endif
                )
            {
                throw new ModuleLoadException(x.Message, reader.Offset, x);
            }
        }

        return imports =>
        {
            try
            {
                return (Instance<TExports>)constructor.Invoke([imports]);
            }
            catch (TargetInvocationException x)
#if DEBUG
            when (!System.Diagnostics.Debugger.IsAttached)
#endif
            {
                ExceptionDispatchInfo.Capture(x.InnerException ?? x).Throw();
                throw;
            }
        };
    }

    private readonly struct Local(Reader reader)
    {
        public readonly uint Count = reader.ReadVarUInt32();
        public readonly WebAssemblyValueType Type = (WebAssemblyValueType)reader.ReadVarInt7();
    }

    const TypeAttributes ClassAttributes =
        TypeAttributes.Public |
        TypeAttributes.Class |
        TypeAttributes.BeforeFieldInit
        ;

    const MethodAttributes ConstructorAttributes =
        MethodAttributes.Public |
        MethodAttributes.HideBySig |
        MethodAttributes.SpecialName |
        MethodAttributes.RTSpecialName
        ;

    const MethodAttributes InternalFunctionAttributes =
        MethodAttributes.Assembly |
        MethodAttributes.Static |
        MethodAttributes.HideBySig
        ;

    const MethodAttributes ExportedFunctionAttributes =
        MethodAttributes.Public |
        MethodAttributes.Virtual |
        MethodAttributes.Final |
        MethodAttributes.HideBySig
        ;

    const FieldAttributes PrivateReadonlyField =
        FieldAttributes.Private |
        FieldAttributes.InitOnly
        ;

    private static ConstructorInfo FromBinary(
        Reader reader,
        CompilerConfiguration configuration,
        Type instanceContainer,
        Type exportContainer
        )
    {
#if NETSTANDARD
        if (configuration == null)
            throw new ArgumentNullException(nameof(configuration));
#else
        ArgumentNullException.ThrowIfNull(configuration, nameof(configuration));
#endif

        if (reader.ReadUInt32() != Module.Magic)
            throw new ModuleLoadException("File preamble magic value is incorrect.", 0);

        switch (reader.ReadUInt32())
        {
            case 0x1: //First release
                break;
            default:
                throw new ModuleLoadException("Unsupported version, only version 0x1 is accepted.", 4);
        }

        uint memoryPagesMinimum;
        uint memoryPagesMaximum = 0;

        Signature[]? signatures = null;
        Signature[]? functionSignatures = null;
        KeyValuePair<string, uint>[]? exportedFunctions = null;
        var previousSection = Section.None;

        // NOTE: uncomment when you need to see the IL generated, also see end of this method
        //var builder = new PersistedAssemblyBuilder(new AssemblyName("MyAssembly"), typeof(object).Assembly);

        var builder = AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName("CompiledWebAssembly"),
            AssemblyBuilderAccess.RunAndCollect);
        
        var module = builder.DefineDynamicModule("CompiledWebAssembly");

        var context = new CompilationContext(configuration);
        var exportsBuilder = context.CheckedExportsBuilder = module.DefineType("CompiledExports", ClassAttributes, exportContainer);
        MethodBuilder? importedMemoryProvider = null;

        ILGenerator instanceConstructorIL;
        {
            var instanceConstructor = exportsBuilder.DefineConstructor(
                ConstructorAttributes,
                CallingConventions.Standard,
                [typeof(IDictionary<string, IDictionary<string, RuntimeImport>>)]
                );
            instanceConstructorIL = instanceConstructor.GetILGenerator();
            {
                var usableConstructor = exportContainer.GetTypeInfo().DeclaredConstructors.FirstOrDefault(c => c.GetParameters().Length == 0);
                if (usableConstructor != null)
                {
                    instanceConstructorIL.Emit(OpCodes.Ldarg_0);
                    instanceConstructorIL.Emit(OpCodes.Call, usableConstructor);
                }
            }
        }

        var importedFunctions = 0;
        var importedGlobals = 0;
        var codeSectionFound = false;
        MethodInfo[]? internalFunctions = null;
        GlobalInfo[]? globals = null;
        MethodInfo? startFunction = null;
        var dataSegments = 0u;
        var delegateInvokersByTypeIndex = context.DelegateInvokersByTypeIndex;
        var delegateRemappersByType = context.DelegateRemappersByType;
        var emptyTypes = Type.EmptyTypes;

        var preSectionOffset = reader.Offset;
        while (reader.TryReadVarUInt7(out var id)) //At points where TryRead is used, the stream can safely end.
        {
            if (id != 0 && ((Section)id).Position() < previousSection.Position())
                throw new ModuleLoadException($"Sections out of order; section {(Section)id} encounterd after {previousSection}.", preSectionOffset);
            var payloadLength = reader.ReadVarUInt32();
            var payloadOffset = reader.Offset;

            switch ((Section)id)
            {
                case Section.None:
                    {
                        var preNameOffset = reader.Offset;
                        reader.ReadString(reader.ReadVarUInt32()); //Name
                        reader.ReadBytes(payloadLength - checked((uint)(reader.Offset - preNameOffset))); //Content
                    }
                    break;

                case Section.Type:
                    {
                        signatures = context.Types = new Signature[reader.ReadVarUInt32()];

                        for (var i = 0; i < signatures.Length; i++)
                            signatures[i] = new Signature(reader, (uint)i);
                    }
                    break;

                case Section.Import:
                    (
                        importedMemoryProvider,
                        importedFunctions,
                        internalFunctions,
                        functionSignatures,
                        importedGlobals,
                        globals
                    ) = SectionImport(reader, context, importedMemoryProvider, configuration, signatures, exportsBuilder, instanceConstructorIL, emptyTypes);
                    break;

                case Section.Function:
                    {
                        var importedFunctionCount = internalFunctions?.Length ?? 0;
                        var functionIndexSize = checked((int)(importedFunctionCount + reader.ReadVarUInt32()));
                        if (functionSignatures != null)
                        {
                            Array.Resize(ref functionSignatures, functionIndexSize);
                            context.FunctionSignatures = functionSignatures;
                        }
                        else
                        {
                            functionSignatures = context.FunctionSignatures = new Signature[functionIndexSize];
                        }
                        if (importedFunctionCount != 0)
                        {
                            Array.Resize(ref internalFunctions, functionSignatures.Length);
                            context.Methods = internalFunctions;
                        }
                        else
                        {
                            internalFunctions = context.Methods = new MethodInfo[functionSignatures.Length];
                        }

                        if (signatures == null)
                            throw new InvalidOperationException();

                        for (var i = importedFunctionCount; i < functionSignatures.Length; i++)
                        {
                            var signature = functionSignatures[i] = signatures[reader.ReadVarUInt32()];
                            var parms = signature.ParameterTypes.Concat([exportsBuilder]).ToArray();
                            internalFunctions[i] = exportsBuilder.DefineMethod(
                                $"👻 {i}",
                                InternalFunctionAttributes,
                                CallingConventions.Standard,
                                signature.ReturnTypes.FirstOrDefault(),
                                parms
                                );
                        }
                    }
                    break;

                case Section.Table:
                    {
                        var preCountOffset = reader.Offset;
                        var count = reader.ReadVarUInt32();

                        for (var i = 0; i < count; i++)
                        {
                            var preElementTypeOffset = reader.Offset;
                            var elementType = (ElementType)reader.ReadVarInt7();
                            if (elementType != ElementType.FunctionReference)
                                throw new ModuleLoadException($"The only supported table element type is {nameof(ElementType.FunctionReference)}, found {elementType}", preElementTypeOffset);

                            // Tables defined here follow the imported ones in the table index space.
                            var limits = new ResizableLimits(reader);
                            var table = CreateFunctionTableField(exportsBuilder, context.Tables.Count);
                            context.Tables.Add(table);
                            instanceConstructorIL.EmitLoadArg(0);
                            instanceConstructorIL.EmitLoadConstant(limits.Minimum);
                            if (limits.Maximum.HasValue)
                            {
                                instanceConstructorIL.EmitLoadConstant(limits.Maximum);
                                instanceConstructorIL.Emit(OpCodes.Newobj, typeof(uint?)
                                    .GetTypeInfo()
                                    .DeclaredConstructors
                                    .Where(constructor =>
                                    {
                                        var parms = constructor.GetParameters();
                                        return parms.Length == 1 && parms[0].ParameterType == typeof(uint);
                                    })
                                    .Single());
                                instanceConstructorIL.Emit(OpCodes.Newobj, typeof(FunctionTable)
                                    .GetTypeInfo()
                                    .DeclaredConstructors
                                    .Where(constructor =>
                                    {
                                        var parms = constructor.GetParameters();
                                        return parms.Length == 2
                                            && parms[0].ParameterType == typeof(uint)
                                            && parms[1].ParameterType == typeof(uint?);
                                    })
                                    .Single());
                            }
                            else
                            {
                                instanceConstructorIL.Emit(OpCodes.Newobj, typeof(FunctionTable)
                                    .GetTypeInfo()
                                    .DeclaredConstructors
                                    .Where(constructor =>
                                    {
                                        var parms = constructor.GetParameters();
                                        return parms.Length == 1 && parms[0].ParameterType == typeof(uint);
                                    })
                                    .Single());
                            }
                            instanceConstructorIL.Emit(OpCodes.Stfld, table);
                        }
                    }
                    break;

                case Section.Memory:
                    {
                        var count = reader.ReadVarUInt32();
                        if (count == 0)
                            break;

                        exportsBuilder.AddInterfaceImplementation(typeof(IDisposable));

                        var dispose = exportsBuilder.DefineMethod(
                            "Dispose",
                            MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.HideBySig | MethodAttributes.NewSlot,
                            CallingConventions.HasThis,
                            typeof(void),
                            emptyTypes
                            );

                        var disposeIL = dispose.GetILGenerator();

                        // Memories defined here follow the imported ones in the memory index space.
                        for (var i = 0; i < count; i++)
                        {
                            var preLimitsOffset = reader.Offset;
                            var setFlags = (ResizableLimits.Flags)reader.ReadVarUInt32();
                            memoryPagesMinimum = reader.ReadVarUInt32();
                            if ((setFlags & ResizableLimits.Flags.Maximum) != 0)
                            {
                                var declaredMaximum = reader.ReadVarUInt32();
                                ValidateMemoryLimits(memoryPagesMinimum, declaredMaximum, preLimitsOffset);
                                memoryPagesMaximum = Math.Min(declaredMaximum, uint.MaxValue / Memory.PageSize);
                            }
                            else
                            {
                                ValidateMemoryLimits(memoryPagesMinimum, null, preLimitsOffset);
                                memoryPagesMaximum = uint.MaxValue / Memory.PageSize;
                            }

                            var memory = CreateMemoryField(exportsBuilder, context.Memories.Count);
                            context.Memories.Add(memory);

                            instanceConstructorIL.Emit(OpCodes.Ldarg_0);
                            Instructions.Int32Constant.Emit(instanceConstructorIL, (int)memoryPagesMinimum);
                            Instructions.Int32Constant.Emit(instanceConstructorIL, (int)memoryPagesMaximum);
                            instanceConstructorIL.Emit(OpCodes.Newobj, typeof(uint?).GetTypeInfo().DeclaredConstructors.Where(info =>
                            {
                                var parms = info.GetParameters();
                                return parms.Length == 1 && parms[0].ParameterType == typeof(uint);
                            }).First());

                            instanceConstructorIL.Emit(OpCodes.Newobj, typeof(UnmanagedMemory).GetTypeInfo().DeclaredConstructors.Where(info =>
                            {
                                var parms = info.GetParameters();
                                return parms.Length == 2 && parms[0].ParameterType == typeof(uint) && parms[1].ParameterType == typeof(uint?);
                            }).First());

                            instanceConstructorIL.Emit(OpCodes.Stfld, memory);

                            disposeIL.Emit(OpCodes.Ldarg_0);
                            disposeIL.Emit(OpCodes.Ldfld, memory);
                            disposeIL.Emit(OpCodes.Call, typeof(UnmanagedMemory)
                                .GetTypeInfo()
                                .DeclaredMethods
                                .Where(info =>
                                info.ReturnType == typeof(void)
                                && info.GetParameters().Length == 0
                                && info.Name == nameof(UnmanagedMemory.Dispose))
                                .First());
                        }

                        disposeIL.Emit(OpCodes.Ret);
                    }
                    break;

                case Section.Global:
                    globals = SectionGlobal(reader, context, globals, exportsBuilder, instanceConstructorIL, importedGlobals);
                    break;

                case Section.Export:
                    exportedFunctions = SectionExport(reader, context.Tables, exportsBuilder, emptyTypes, context.Memories, globals);
                    break;

                case Section.Start:
                    if (internalFunctions == null)
                        throw new ModuleLoadException("Start section created without any functions.", preSectionOffset);
                    startFunction = SectionStart(reader, internalFunctions);
                    break;

                case Section.Element:
                    SectionElement(reader, context, instanceConstructorIL, functionSignatures, internalFunctions, delegateInvokersByTypeIndex, configuration, exportsBuilder);
                    break;

                case Section.Code:
                    if (functionSignatures == null)
                        throw new InvalidOperationException($"Code section found but {nameof(functionSignatures)} is null");
                    if (internalFunctions == null)
                        throw new InvalidOperationException($"Code section found but {nameof(internalFunctions)} is null");
                    SectionCode(reader, context, functionSignatures, internalFunctions, importedFunctions);
                    codeSectionFound = true;
                    break;

                case Section.Data:
                    dataSegments = SectionData(reader, context, instanceConstructorIL, exportsBuilder);
                    break;

                case Section.DataCount:
                    context.DataCount = reader.ReadVarUInt32();
                    break;

                default:
                    throw new ModuleLoadException($"Unrecognized section type {(Section)id}.", preSectionOffset);
            }

            if (reader.Offset - payloadOffset != payloadLength)
                throw new ModuleLoadException($"Section {(Section)id} declares a size of {payloadLength} bytes but contains {reader.Offset - payloadOffset}.", payloadOffset);

            preSectionOffset = reader.Offset;
            previousSection = (Section)id;
        }

        if (!codeSectionFound && functionSignatures != null && functionSignatures.Length != importedFunctions)
            throw new ModuleLoadException($"Function and code sections have inconsistent lengths: {functionSignatures.Length - importedFunctions} functions are declared but there is no code section.", reader.Offset);

        if (context.DataCount is uint dataCount && dataCount != dataSegments)
            throw new ModuleLoadException($"Data count section declares {dataCount} data segments but the data section has {dataSegments}.", preSectionOffset);

        if (exportedFunctions != null && exportedFunctions.Length != 0)
        {
            if (functionSignatures == null)
                throw new InvalidOperationException();
            if (internalFunctions == null)
                throw new InvalidOperationException();

            var exportedOverloads = new HashSet<string>();

            for (var i = 0; i < exportedFunctions.Length; i++)
            {
                var exported = exportedFunctions[i];
                var signature = functionSignatures[exported.Value];

                // Two exports of one name and one signature cannot be told apart, as overloads or otherwise.
                if (!exportedOverloads.Add($"{exported.Key}\0{string.Join(',', signature.RawParameterTypes)}\0{string.Join(',', signature.RawReturnTypes)}"))
                    throw new ModuleLoadException($"Duplicate export name \"{exported.Key}\".", reader.Offset);

                var method = exportsBuilder.DefineMethod(
                    NameCleaner.CleanName(exported.Key),
                    ExportedFunctionAttributes,
                    CallingConventions.HasThis,
                    signature.ReturnTypes.FirstOrDefault(),
                    signature.ParameterTypes
                    );
                method.SetCustomAttribute(NativeExportAttribute.Emit(ExternalKind.Function, exported.Key));

                var il = method.GetILGenerator();
                for (var parm = 0; parm < signature.ParameterTypes.Length; parm++)
                    il.Emit(OpCodes.Ldarg, parm + 1);

                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Call, internalFunctions[exported.Value]);
                il.Emit(OpCodes.Ret);
            }
        }

        if (startFunction != null)
        {
            instanceConstructorIL.Emit(OpCodes.Ldarg_0);
            instanceConstructorIL.Emit(OpCodes.Call, startFunction);
        }

        instanceConstructorIL.Emit(OpCodes.Ret); //Finish the constructor.
        var exportInfo = exportsBuilder.CreateTypeInfo();

        TypeInfo instance;
        {
            var instanceBuilder = module.DefineType("CompiledInstance", ClassAttributes, instanceContainer);
            var instanceConstructor = instanceBuilder.DefineConstructor(
                ConstructorAttributes,
                CallingConventions.Standard,
                [typeof(IDictionary<string, IDictionary<string, RuntimeImport>>)]
                );
            var il = instanceConstructor.GetILGenerator();
            var memoryAllocated = checked(memoryPagesMaximum * Memory.PageSize);

            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Newobj, exportInfo.DeclaredConstructors.First());
            il.Emit(OpCodes.Call, instanceContainer
                .GetTypeInfo()
                .DeclaredConstructors
                .First(info => info.GetParameters()
                .FirstOrDefault()
                ?.ParameterType == exportContainer
                )
                );
            il.Emit(OpCodes.Ret);

            instance = instanceBuilder.CreateTypeInfo();
        }

        module.CreateGlobalFunctions();
        
        // NOTE: uncomment when you need to see the IL generated
        // builder.Save("CompiledWebAssembly.dll");
        return instance.DeclaredConstructors.First();
    }

    private static (
        MethodBuilder? importedMemoryProvider,
        int importedFunctions,
        MethodInfo[] internalFunctions,
        Signature[] functionSignatures,
        int importedGlobals,
        GlobalInfo[] globals
    ) SectionImport(Reader reader, CompilationContext context, MethodBuilder? importedMemoryProvider, CompilerConfiguration configuration, Signature[]? signatures, TypeBuilder exportsBuilder, ILGenerator instanceConstructorIL, Type[] emptyTypes)
    {
        var count = checked((int)reader.ReadVarUInt32());
        var functionImports = new List<MethodInfo>(count);
        var functionImportTypes = new List<Signature>(count);
        var globalImports = new List<GlobalInfo>(count);
        var missingDelegates = new List<MissingDelegateType>();

        for (var i = 0; i < count; i++)
        {
            var moduleName = reader.ReadString(reader.ReadVarUInt32());
            var fieldName = reader.ReadString(reader.ReadVarUInt32());

            var preKindOffset = reader.Offset;
            var kind = (ExternalKind)reader.ReadByte();

            switch (kind)
            {
                case ExternalKind.Function:
                    {
                        var preTypeIndexOffset = reader.Offset;
                        var typeIndex = reader.ReadVarUInt32();
                        if (signatures == null)
                            throw new InvalidOperationException();
                        if (typeIndex >= signatures.Length)
                            throw new ModuleLoadException($"Requested type index {typeIndex} but only {signatures.Length} are available.", preTypeIndexOffset);
                        var signature = signatures[typeIndex];
                        var del = configuration.GetDelegateForType(signature.ParameterTypes.Length, signature.ReturnTypes.Length);
                        if (del == null)
                        {
                            missingDelegates.Add(new MissingDelegateType(moduleName, fieldName, signature));
                            continue;
                        }

                        var typedDelegate = del.IsGenericTypeDefinition ? del.MakeGenericType([.. signature.ParameterTypes, .. signature.ReturnTypes]) : del;
                        var delField = $"➡ {moduleName}::{fieldName}";
                        var delFieldBuilder = exportsBuilder.DefineField(delField, typedDelegate, PrivateReadonlyField);

                        var invoker = exportsBuilder.DefineMethod(
                            $"Invoke {delField}",
                            InternalFunctionAttributes,
                            CallingConventions.Standard,
                            signature.ReturnTypes.Length != 0 ? signature.ReturnTypes[0] : null,
                            [.. signature.ParameterTypes, exportsBuilder]
                            );

                        var invokerIL = invoker.GetILGenerator();
                        invokerIL.EmitLoadArg(signature.ParameterTypes.Length);
                        invokerIL.Emit(OpCodes.Ldfld, delFieldBuilder);

                        for (ushort arg = 0; arg < signature.ParameterTypes.Length; arg++)
                        {
                            invokerIL.EmitLoadArg(arg);
                        }

                        invokerIL.Emit(OpCodes.Callvirt, typedDelegate.GetRuntimeMethod(nameof(Action.Invoke), signature.ParameterTypes)!);
                        invokerIL.Emit(OpCodes.Ret);

                        instanceConstructorIL.Emit(OpCodes.Ldarg_0);
                        instanceConstructorIL.Emit(OpCodes.Ldarg_1);
                        instanceConstructorIL.Emit(OpCodes.Ldstr, moduleName);
                        instanceConstructorIL.Emit(OpCodes.Ldstr, fieldName);
                        instanceConstructorIL.Emit(OpCodes.Call,
                            typeof(Helpers)
                            .GetTypeInfo()
                            .GetDeclaredMethod(nameof(Helpers.FindImport))!
                            .MakeGenericMethod(typeof(FunctionImport))
                            );
                        instanceConstructorIL.Emit(OpCodes.Callvirt,
                            typeof(FunctionImport)
                            .GetTypeInfo()
                            .GetDeclaredProperty(nameof(FunctionImport.Method))!
                            .GetMethod!);
                        ImportException.EmitTryCast(instanceConstructorIL, typedDelegate);
                        instanceConstructorIL.Emit(OpCodes.Stfld, delFieldBuilder);

                        functionImports.Add(invoker);
                        functionImportTypes.Add(signature);
                    }
                    break;
                case ExternalKind.Table:
                    {
                        var preElementTypeoffset = reader.Offset;
                        var elementType = (ElementType)reader.ReadVarInt7();
                        if (elementType != ElementType.FunctionReference)
                            throw new ModuleLoadException($"{moduleName}::{fieldName} imported table type of  kind of {elementType} is not recognized.", preElementTypeoffset);

                        var limits = new ResizableLimits(reader);

                        var table = CreateFunctionTableField(exportsBuilder, context.Tables.Count);
                        context.Tables.Add(table);
                        instanceConstructorIL.Emit(OpCodes.Ldarg_0);
                        instanceConstructorIL.Emit(OpCodes.Ldarg_1);
                        instanceConstructorIL.Emit(OpCodes.Ldstr, moduleName);
                        instanceConstructorIL.Emit(OpCodes.Ldstr, fieldName);
                        instanceConstructorIL.Emit(OpCodes.Call,
                            typeof(Helpers)
                            .GetTypeInfo()
                            .GetDeclaredMethod(nameof(Helpers.FindImport))!
                            .MakeGenericMethod(typeof(FunctionTable))
                            );
                        ImportException.EmitTableLimitsCheck(instanceConstructorIL, limits, moduleName, fieldName);
                        instanceConstructorIL.Emit(OpCodes.Stfld, table);
                    }
                    break;
                case ExternalKind.Memory:
                    {
                        var preLimitsOffset = reader.Offset;
                        var limits = new ResizableLimits(reader);
                        ValidateMemoryLimits(limits.Minimum, limits.Maximum, preLimitsOffset);

                        var typedDelegate = typeof(Func<UnmanagedMemory>);
                        var delField = $"➡ {moduleName}::{fieldName}";
                        var delFieldBuilder = exportsBuilder.DefineField(delField, typedDelegate, PrivateReadonlyField);

                        importedMemoryProvider = exportsBuilder.DefineMethod(
                            $"Invoke {delField}",
                            InternalFunctionAttributes,
                            CallingConventions.Standard,
                            typeof(UnmanagedMemory),
                            [exportsBuilder]
                            );

                        var invokerIL = importedMemoryProvider.GetILGenerator();
                        invokerIL.EmitLoadArg(0);
                        invokerIL.Emit(OpCodes.Ldfld, delFieldBuilder);
                        invokerIL.Emit(OpCodes.Callvirt, typedDelegate.GetRuntimeMethod(nameof(Func<UnmanagedMemory>.Invoke), emptyTypes)!);
                        invokerIL.Emit(OpCodes.Ret);

                        instanceConstructorIL.Emit(OpCodes.Ldarg_0);
                        instanceConstructorIL.Emit(OpCodes.Ldarg_1);
                        instanceConstructorIL.Emit(OpCodes.Ldstr, moduleName);
                        instanceConstructorIL.Emit(OpCodes.Ldstr, fieldName);
                        instanceConstructorIL.Emit(OpCodes.Call,
                            typeof(Helpers)
                            .GetTypeInfo()
                            .GetDeclaredMethod(nameof(Helpers.FindImport))!
                            .MakeGenericMethod(typeof(MemoryImport))
                            );
                        instanceConstructorIL.Emit(OpCodes.Callvirt,
                            typeof(MemoryImport)
                            .GetTypeInfo()
                            .GetDeclaredProperty(nameof(MemoryImport.Method))!
                            .GetMethod!);
                        ImportException.EmitTryCast(instanceConstructorIL, typedDelegate);
                        instanceConstructorIL.Emit(OpCodes.Stfld, delFieldBuilder);

                        var memory = CreateMemoryField(exportsBuilder, context.Memories.Count);
                        context.Memories.Add(memory);
                        instanceConstructorIL.Emit(OpCodes.Ldarg_0);
                        instanceConstructorIL.Emit(OpCodes.Ldarg_0);
                        instanceConstructorIL.Emit(OpCodes.Call, importedMemoryProvider);
                        ImportException.EmitMemoryLimitsCheck(instanceConstructorIL, limits, moduleName, fieldName);
                        instanceConstructorIL.Emit(OpCodes.Stfld, memory);
                    }
                    break;
                case ExternalKind.Global:
                    {
                        var contentType = (WebAssemblyValueType)reader.ReadVarInt7();
                        var mutable = reader.ReadVarUInt1() == 1;

                        var typedDelegate = typeof(Func<>).MakeGenericType([contentType.ToSystemType()]);
                        var delField = $"➡ Get {moduleName}::{fieldName}";
                        var delFieldBuilder = exportsBuilder.DefineField(delField, typedDelegate, PrivateReadonlyField);

                        var getterInvoker = exportsBuilder.DefineMethod(
                            $"Invoke {delField}",
                            InternalFunctionAttributes,
                            CallingConventions.Standard,
                            contentType.ToSystemType(),
                            [exportsBuilder]
                            );

                        var invokerIL = getterInvoker.GetILGenerator();
                        invokerIL.EmitLoadArg(0);
                        invokerIL.Emit(OpCodes.Ldfld, delFieldBuilder);
                        invokerIL.Emit(OpCodes.Callvirt, typedDelegate.GetRuntimeMethod(nameof(Func<WebAssemblyValueType>.Invoke), emptyTypes)!);
                        invokerIL.Emit(OpCodes.Ret);

                        instanceConstructorIL.Emit(OpCodes.Ldarg_0);
                        instanceConstructorIL.Emit(OpCodes.Ldarg_1);
                        instanceConstructorIL.Emit(OpCodes.Ldstr, moduleName);
                        instanceConstructorIL.Emit(OpCodes.Ldstr, fieldName);
                        instanceConstructorIL.Emit(OpCodes.Call,
                            typeof(Helpers)
                            .GetTypeInfo()
                            .GetDeclaredMethod(nameof(Helpers.FindImport))!
                            .MakeGenericMethod(typeof(GlobalImport))
                            );

                        if (!mutable)
                        {
                            // An immutable import only links against an immutable global.  The opposite mismatch
                            // needs no check of its own: a missing setter fails the cast further down.
                            var isImmutable = instanceConstructorIL.DefineLabel();
                            instanceConstructorIL.Emit(OpCodes.Dup);
                            instanceConstructorIL.Emit(OpCodes.Callvirt,
                                typeof(GlobalImport)
                                .GetTypeInfo()
                                .GetDeclaredProperty(nameof(GlobalImport.Setter))!
                                .GetMethod!);
                            instanceConstructorIL.Emit(OpCodes.Brfalse, isImmutable);
                            instanceConstructorIL.Emit(OpCodes.Ldstr, $"Import for {moduleName}::{fieldName} is mutable, but the module requires an immutable global.");
                            instanceConstructorIL.Emit(OpCodes.Newobj, typeof(ImportException).GetTypeInfo().DeclaredConstructors.First(c =>
                            {
                                var parms = c.GetParameters();
                                return parms.Length == 1 && parms[0].ParameterType == typeof(string);
                            }));
                            instanceConstructorIL.Emit(OpCodes.Throw);
                            instanceConstructorIL.MarkLabel(isImmutable);
                        }

                        instanceConstructorIL.Emit(OpCodes.Callvirt,
                            typeof(GlobalImport)
                            .GetTypeInfo()
                            .GetDeclaredProperty(nameof(GlobalImport.Getter))!
                            .GetMethod!);
                        ImportException.EmitTryCast(instanceConstructorIL, typedDelegate);
                        instanceConstructorIL.Emit(OpCodes.Stfld, delFieldBuilder);

                        MethodBuilder? setterInvoker;
                        if (!mutable)
                        {
                            setterInvoker = null;
                        }
                        else
                        {
                            typedDelegate = typeof(Action<>).MakeGenericType([contentType.ToSystemType()]);
                            delField = $"➡ Set {moduleName}::{fieldName}";
                            delFieldBuilder = exportsBuilder.DefineField(delField, typedDelegate, PrivateReadonlyField);

                            setterInvoker = exportsBuilder.DefineMethod(
                            $"Invoke {delField}",
                            InternalFunctionAttributes,
                            CallingConventions.Standard,
                            null,
                            [contentType.ToSystemType(), exportsBuilder]
                            );

                            invokerIL = setterInvoker.GetILGenerator();
                            invokerIL.EmitLoadArg(1);
                            invokerIL.Emit(OpCodes.Ldfld, delFieldBuilder);
                            invokerIL.EmitLoadArg(0);
                            invokerIL.Emit(OpCodes.Callvirt, typedDelegate.GetRuntimeMethod(nameof(Action<WebAssemblyValueType>.Invoke), [contentType.ToSystemType()])!);
                            invokerIL.Emit(OpCodes.Ret);

                            instanceConstructorIL.Emit(OpCodes.Ldarg_0);
                            instanceConstructorIL.Emit(OpCodes.Ldarg_1);
                            instanceConstructorIL.Emit(OpCodes.Ldstr, moduleName);
                            instanceConstructorIL.Emit(OpCodes.Ldstr, fieldName);
                            instanceConstructorIL.Emit(OpCodes.Call,
                                typeof(Helpers)
                                .GetTypeInfo()
                                .GetDeclaredMethod(nameof(Helpers.FindImport))!
                                .MakeGenericMethod(typeof(GlobalImport))
                                );
                            instanceConstructorIL.Emit(OpCodes.Callvirt,
                                typeof(GlobalImport)
                                .GetTypeInfo()
                                .GetDeclaredProperty(nameof(GlobalImport.Setter))!
                                .GetMethod!);
                            ImportException.EmitTryCast(instanceConstructorIL, typedDelegate);
                            instanceConstructorIL.Emit(OpCodes.Stfld, delFieldBuilder);
                        }

                        globalImports.Add(new GlobalInfo(contentType, true, getterInvoker, setterInvoker));
                    }
                    break;
                default:
                    throw new ModuleLoadException($"{moduleName}::{fieldName} imported external kind of {kind} is not recognized.", preKindOffset);
            }
        }

        if (missingDelegates.Count != 0)
            throw new MissingDelegateTypesException(missingDelegates);

        context.Methods = [.. functionImports];
        context.FunctionSignatures = [.. functionImportTypes];
        context.Globals = [.. globalImports];

        return (
            importedMemoryProvider,
            functionImports.Count,
            context.Methods,
            context.FunctionSignatures,
            globalImports.Count,
            context.Globals
        );
    }

    static GlobalInfo[] SectionGlobal(Reader reader, CompilationContext context, GlobalInfo[]? globals, TypeBuilder exportsBuilder, ILGenerator instanceConstructorIL, int importedGlobals)
    {
        var count = reader.ReadVarUInt32();
        if (globals != null)
        {
            Array.Resize(ref globals, checked((int)(globals.Length + count)));
            context.Globals = globals;
        }
        else
        {
            globals = context.Globals = new GlobalInfo[count];
        }

        var emptySignature = Signature.Empty;

        for (var i = 0; i < count; i++)
        {
            var contentType = (WebAssemblyValueType)reader.ReadVarInt7();
            var isMutable = reader.ReadVarUInt1() == 1;
            var initializer = Instruction.ParseInitializerExpression(reader).ToArray();

            // A global that takes its value from another one can only do so once there is an instance to read that one
            // from, so it is kept in a field like a mutable global, just without a way to set it.
            var usesField = isMutable || initializer.Any(instruction => instruction.OpCode == OpCode.GlobalGet);

            var getter = exportsBuilder.DefineMethod(
                $"🌍 Get {i}",
                InternalFunctionAttributes,
                CallingConventions.Standard,
                contentType.ToSystemType(),
                usesField ? [exportsBuilder] : null
                );

            var il = getter.GetILGenerator();
            var getterSignature = new Signature(contentType);
            MethodBuilder? setter;

            if (!usesField)
            {
                context.Reset(
                    il,
                    getterSignature,
                    getterSignature.RawParameterTypes
                    );

                foreach (var instruction in initializer)
                {
                    instruction.Compile(context);
                    context.Previous = instruction.OpCode;
                }

                setter = null;
            }
            else //Mutable, or immutable and read from another global
            {
                var field = exportsBuilder.DefineField(
                    $"🌍 {i}",
                    contentType.ToSystemType(),
                    FieldAttributes.Private | (isMutable ? 0 : FieldAttributes.InitOnly)
                    );

                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldfld, field);
                il.Emit(OpCodes.Ret);

                if (isMutable)
                {
                    setter = exportsBuilder.DefineMethod(
                    $"🌍 Set {i}",
                        InternalFunctionAttributes,
                        CallingConventions.Standard,
                        typeof(void),
                        [contentType.ToSystemType(), exportsBuilder]
                        );

                    il = setter.GetILGenerator();
                    il.Emit(OpCodes.Ldarg_1);
                    il.Emit(OpCodes.Ldarg_0);
                    il.Emit(OpCodes.Stfld, field);
                    il.Emit(OpCodes.Ret);
                }
                else
                {
                    setter = null;
                }

                context.Reset(
                    instanceConstructorIL,
                    emptySignature,
                    emptySignature.RawParameterTypes
                    );

                context.EmitLoadThis();
                var ended = false;

                foreach (var instruction in initializer)
                {
                    if (ended)
                        throw new CompilerException("Only a single End is allowed within an initializer expression.");

                    if (instruction.OpCode == OpCode.End)
                    {
                        context.Emit(OpCodes.Stfld, field);
                        ended = true;
                        continue;
                    }

                    instruction.Compile(context);
                    context.Previous = instruction.OpCode;
                }
            }

            globals[importedGlobals + i] = new GlobalInfo(contentType, usesField, getter, setter);
        }

        return globals;
    }

    static KeyValuePair<string, uint>[] SectionExport(Reader reader, List<FieldBuilder> tables, TypeBuilder exportsBuilder, Type[] emptyTypes, List<FieldBuilder> memories, GlobalInfo[]? globals)
    {
        const MethodAttributes exportedPropertyAttributes = MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName | MethodAttributes.Virtual | MethodAttributes.Final;
        var totalExports = reader.ReadVarUInt32();
        var xFunctions = new List<KeyValuePair<string, uint>>((int)Math.Min(int.MaxValue, totalExports));
        var isFunctionByName = new Dictionary<string, bool>();

        for (var i = 0; i < totalExports; i++)
        {
            var preNameOffset = reader.Offset;
            var name = reader.ReadString(reader.ReadVarUInt32());
            var preKindOffset = reader.Offset;
            var kind = (ExternalKind)reader.ReadByte();
            var preIndexOffset = reader.Offset;
            var index = reader.ReadVarUInt32();

            // Export names have to be unique.  Functions that share a name are let through here because they become
            // .NET overloads when their signatures differ, which is checked once the signatures are at hand.
            if (!isFunctionByName.TryAdd(name, kind == ExternalKind.Function) && !(kind == ExternalKind.Function && isFunctionByName[name]))
                throw new ModuleLoadException($"Duplicate export name \"{name}\".", preNameOffset);

            switch (kind)
            {
                case ExternalKind.Function:
                    xFunctions.Add(new KeyValuePair<string, uint>(name, index));
                    break;
                case ExternalKind.Table:
                    if (tables.Count == 0)
                        throw new ModuleLoadException("Can't export a table without defining or importing one.", preKindOffset);
                    if (index >= tables.Count)
                        throw new ModuleLoadException($"Exported table index of {index} is greater than the number of tables {tables.Count}.", preIndexOffset);

                    {
                        var tableGetter = exportsBuilder.DefineMethod("get_" + name,
                            exportedPropertyAttributes,
                            CallingConventions.HasThis,
                            typeof(FunctionTable),
                            emptyTypes
                            );
                        var getterIL = tableGetter.GetILGenerator();
                        getterIL.Emit(OpCodes.Ldarg_0);
                        getterIL.Emit(OpCodes.Ldfld, tables[(int)index]);
                        getterIL.Emit(OpCodes.Ret);

                        // As for a memory: the attribute goes on the property, where the conversion of exports to
                        // imports looks for it.  On the getter, an exported table could not be imported by another module.
                        var tableProperty = exportsBuilder.DefineProperty(name, PropertyAttributes.None, typeof(FunctionTable), emptyTypes);
                        tableProperty.SetCustomAttribute(NativeExportAttribute.Emit(ExternalKind.Table, name));
                        tableProperty.SetGetMethod(tableGetter);
                    }
                    break;
                case ExternalKind.Memory:
                    if (index != 0 && index >= memories.Count)
                        throw new ModuleLoadException($"Exported memory index of {index} is greater than the number of memories {memories.Count}.", preIndexOffset);
                    if (memories.Count == 0)
                        throw new CompilerException("Cannot export linear memory when linear memory is not defined.");

                    {
                        var memoryGetter = exportsBuilder.DefineMethod("get_" + name,
                            exportedPropertyAttributes,
                            CallingConventions.HasThis,
                            typeof(UnmanagedMemory),
                            emptyTypes
                            );
                        var getterIL = memoryGetter.GetILGenerator();
                        getterIL.Emit(OpCodes.Ldarg_0);
                        getterIL.Emit(OpCodes.Ldfld, memories[(int)index]);
                        getterIL.Emit(OpCodes.Ret);

                        // The attribute goes on the property, like that of a global: that is where the conversion of
                        // exports to imports looks for it, and on the getter it left memories out of the result.
                        var memoryProperty = exportsBuilder.DefineProperty(name, PropertyAttributes.None, typeof(UnmanagedMemory), emptyTypes);
                        memoryProperty.SetCustomAttribute(NativeExportAttribute.Emit(ExternalKind.Memory, name));
                        memoryProperty.SetGetMethod(memoryGetter);
                    }
                    break;
                case ExternalKind.Global:
                    if (globals == null)
                        throw new ModuleLoadException($"Exported index {index} is global but no globals are defined.", preIndexOffset);
                    if (index >= globals.Length)
                        throw new ModuleLoadException($"Exported global index of {index} is greater than the number of globals {globals.Length}.", preIndexOffset);

                    {
                        var global = globals[index];
                        var property = exportsBuilder.DefineProperty(name, PropertyAttributes.None, global.Type.ToSystemType(), emptyTypes);
                        property.SetCustomAttribute(NativeExportAttribute.Emit(ExternalKind.Global, name));
                        var wrappedGet = exportsBuilder.DefineMethod("get_" + name,
                            exportedPropertyAttributes,
                            CallingConventions.HasThis,
                            global.Type.ToSystemType(),
                            emptyTypes
                            );

                        var wrappedGetIL = wrappedGet.GetILGenerator();
                        if (global.RequiresInstance)
                            wrappedGetIL.Emit(OpCodes.Ldarg_0);
                        wrappedGetIL.Emit(OpCodes.Call, global.Getter);
                        wrappedGetIL.Emit(OpCodes.Ret);
                        property.SetGetMethod(wrappedGet);

                        var setter = global.Setter;
                        if (setter != null)
                        {
                            var wrappedSet = exportsBuilder.DefineMethod("set_" + name,
                                exportedPropertyAttributes,
                                CallingConventions.HasThis,
                                null,
                                [global.Type.ToSystemType()]
                                );

                            var wrappedSetIL = wrappedSet.GetILGenerator();
                            wrappedSetIL.Emit(OpCodes.Ldarg_1);
                            if (global.RequiresInstance)
                                wrappedSetIL.Emit(OpCodes.Ldarg_0);
                            wrappedSetIL.Emit(OpCodes.Call, setter);
                            wrappedSetIL.Emit(OpCodes.Ret);

                            property.SetSetMethod(wrappedSet);
                        }
                    }
                    break;
                default:
                    throw new NotSupportedException($"Unrecognized export kind {kind}.");
            }
        }

        return [.. xFunctions];
    }

    static MethodInfo SectionStart(Reader reader, MethodInfo[] internalFunctions)
    {
        var preReadOffset = reader.Offset;
        var startIndex = reader.ReadVarInt32();
        if (startIndex >= internalFunctions.Length)
            throw new ModuleLoadException($"Start function of index {startIndex} exceeds available functions of {internalFunctions.Length}", preReadOffset);

        return internalFunctions[startIndex];
    }

    static void SectionElement(Reader reader, CompilationContext context, ILGenerator instanceConstructorIL, Signature[]? functionSignatures, MethodInfo[]? internalFunctions, Dictionary<uint, MethodInfo> delegateInvokersByTypeIndex, CompilerConfiguration configuration, TypeBuilder exportsBuilder)
    {
        var count = reader.ReadVarUInt32();

        if (count == 0)
            return;

        // The method that calls a function with the instance it belongs to, and the constructor of its delegate type.
        var wrappers = new Dictionary<uint, (MethodBuilder Wrapper, ConstructorInfo Constructor)>();

        // Emits one entry of a segment: a delegate for the function, bound to this instance, or null.
        void EmitReference(uint? reference, long offset)
        {
            if (reference is not uint functionIndex)
            {
                instanceConstructorIL.Emit(OpCodes.Ldnull);
                return;
            }

            if (functionSignatures == null || internalFunctions == null || functionIndex >= functionSignatures.Length)
                throw new ModuleLoadException($"Element segment refers to function {functionIndex}, which does not exist.", offset);

            if (!wrappers.TryGetValue(functionIndex, out var wrapper))
            {
                var signature = functionSignatures[functionIndex];
                var parms = signature.ParameterTypes;
                var returns = signature.ReturnTypes;

                if (!delegateInvokersByTypeIndex.TryGetValue(signature.TypeIndex, out var invoker))
                {
                    var del = configuration.GetDelegateForType(parms.Length, returns.Length) ??
                        throw new CompilerException($"Failed to get a delegate for type {signature}.");
                    if (del.IsGenericType)
                        del = del.MakeGenericType([.. parms, .. returns]);

                    delegateInvokersByTypeIndex.Add(signature.TypeIndex, invoker = del.GetTypeInfo().GetDeclaredMethod(nameof(Action.Invoke))!);
                }

                var method = exportsBuilder.DefineMethod(
                    $"📦 {functionIndex}",
                    MethodAttributes.Private | MethodAttributes.HideBySig,
                    returns.Length == 0 ? typeof(void) : returns[0],
                    parms
                    );

                var il = method.GetILGenerator();
                for (var k = 0; k < parms.Length; k++)
                    il.EmitLoadArg(k + 1);
                il.EmitLoadArg(0);
                il.Emit(OpCodes.Call, internalFunctions[functionIndex]);
                il.Emit(OpCodes.Ret);

                wrappers.Add(functionIndex, wrapper = (method, invoker.DeclaringType!.GetTypeInfo().DeclaredConstructors.Single()));
            }

            instanceConstructorIL.EmitLoadArg(0);
            instanceConstructorIL.Emit(OpCodes.Ldftn, wrapper.Wrapper);
            instanceConstructorIL.Emit(OpCodes.Newobj, wrapper.Constructor);
        }

        context.Reset(
            instanceConstructorIL,
            Signature.Empty,
            Signature.Empty.RawParameterTypes
            );
        var block = new Instructions.Block(BlockType.Int32);

        var start = instanceConstructorIL.DeclareLocal(typeof(uint));
        var localFunctionTable = instanceConstructorIL.DeclareLocal(typeof(FunctionTable));
        var setter = FunctionTable.IndexSetter;

        for (var i = 0u; i < count; i++)
        {
            // The kind is three flags: 1 for a segment that is not active, 2 for an explicit table index (if active) or
            // for a declarative segment (if not), and 4 for contents that are expressions instead of function indices.
            var preKindOffset = reader.Offset;
            var kind = reader.ReadVarUInt32();
            if (kind > 7)
                throw new ModuleLoadException($"Element segment kind of {kind} is not recognized.", preKindOffset);

            var usesExpressions = (kind & 4) != 0;
            var isActive = (kind & 1) == 0;
            var isPassive = !isActive && (kind & 2) == 0;

            FieldBuilder? table = null;
            if (isActive)
            {
                var preIndexOffset = reader.Offset;
                var index = (kind & 2) != 0 ? reader.ReadVarUInt32() : 0; // NOTE: index implicitly 0 without the flag.
                if (context.Tables.Count == 0)
                    throw new ModuleLoadException("Element section found without an associated table section or import.", preIndexOffset);
                if (index >= context.Tables.Count)
                    throw new ModuleLoadException($"Element segment table index of {index} is greater than the number of tables {context.Tables.Count}.", preIndexOffset);
                table = context.Tables[(int)index];

                block.Compile(context); //Prevents "end" instruction of the initializer expression from becoming a return.
                foreach (var instruction in Instruction.ParseInitializerExpression(reader))
                {
                    instruction.Compile(context);
                    context.Previous = instruction.OpCode;
                }
                context.Stack.Pop();
                context.BlockContexts.Remove(context.Depth.Count);
                instanceConstructorIL.Emit(OpCodes.Stloc, start);
            }

            if ((kind & 3) != 0)
                Element.ReadContentType(reader, usesExpressions);

            var preElementOffset = reader.Offset;
            var references = new uint?[reader.ReadVarUInt32()];
            for (var j = 0; j < references.Length; j++)
                references[j] = usesExpressions ? Element.ReadReference(reader) : reader.ReadVarUInt32();

            if (table != null)
            {
                context.ElementSegments.Add(null);

                instanceConstructorIL.EmitLoadArg(0);
                instanceConstructorIL.Emit(OpCodes.Ldfld, table);
                instanceConstructorIL.Emit(OpCodes.Stloc, localFunctionTable);

                // The segment has to fit within the table before any of it is written.  Segments that came before it
                // stay written when it does not.  Added as 64-bit values, the start and the length cannot overflow.
                var fits = instanceConstructorIL.DefineLabel();
                instanceConstructorIL.Emit(OpCodes.Ldloc, start);
                instanceConstructorIL.Emit(OpCodes.Conv_U8);
                instanceConstructorIL.Emit(OpCodes.Ldc_I8, (long)references.Length);
                instanceConstructorIL.Emit(OpCodes.Add);
                instanceConstructorIL.Emit(OpCodes.Ldloc, localFunctionTable);
                instanceConstructorIL.Emit(OpCodes.Call, FunctionTable.LengthGetter);
                instanceConstructorIL.Emit(OpCodes.Conv_U8);
                instanceConstructorIL.Emit(OpCodes.Ble_Un, fits);
                instanceConstructorIL.Emit(OpCodes.Ldloc, start);
                instanceConstructorIL.EmitLoadConstant(references.Length);
                instanceConstructorIL.Emit(OpCodes.Newobj, typeof(TableAccessOutOfRangeException).GetConstructor([typeof(uint), typeof(uint)])!);
                instanceConstructorIL.Emit(OpCodes.Throw);
                instanceConstructorIL.MarkLabel(fits);

                for (var j = 0; j < references.Length; j++)
                {
                    instanceConstructorIL.Emit(OpCodes.Ldloc, localFunctionTable);
                    instanceConstructorIL.Emit(OpCodes.Ldloc, start);
                    instanceConstructorIL.EmitLoadConstant(j);
                    instanceConstructorIL.Emit(OpCodes.Add);
                    EmitReference(references[j], preElementOffset);
                    instanceConstructorIL.Emit(OpCodes.Call, setter);
                }
            }
            else if (isPassive)
            {
                // A passive segment is kept for table.init to copy from, until elem.drop clears the field.
                var segment = exportsBuilder.DefineField($"☣ Element Segment {i}", typeof(Delegate[]), FieldAttributes.Private);
                context.ElementSegments.Add(segment);

                instanceConstructorIL.EmitLoadArg(0);
                instanceConstructorIL.EmitLoadConstant(references.Length);
                instanceConstructorIL.Emit(OpCodes.Newarr, typeof(Delegate));
                for (var j = 0; j < references.Length; j++)
                {
                    if (references[j] == null)
                        continue; // The array starts out holding nulls.

                    instanceConstructorIL.Emit(OpCodes.Dup);
                    instanceConstructorIL.EmitLoadConstant(j);
                    EmitReference(references[j], preElementOffset);
                    instanceConstructorIL.Emit(OpCodes.Stelem_Ref);
                }
                instanceConstructorIL.Emit(OpCodes.Stfld, segment);
            }
            else
            {
                // A declarative segment only says which functions are referred to; there is nothing to keep.
                context.ElementSegments.Add(null);
            }
        }
    }

    static void SectionCode(Reader reader, CompilationContext context, Signature[] functionSignatures, MethodInfo[] internalFunctions, int importedFunctions)
    {
        var preBodiesIndex = reader.Offset;
        var functionBodies = reader.ReadVarUInt32();

        if (functionBodies > 0 && (functionSignatures == null || functionSignatures.Length == importedFunctions))
            throw new ModuleLoadException("Code section is invalid when Function section is missing.", preBodiesIndex);
        if (functionBodies != functionSignatures.Length - importedFunctions)
            throw new ModuleLoadException($"Code section has {functionBodies} functions described but {functionSignatures.Length - importedFunctions} were expected.", preBodiesIndex);

        for (var functionBodyIndex = 0; functionBodyIndex < functionBodies; functionBodyIndex++)
        {
            var signature = functionSignatures[importedFunctions + functionBodyIndex];
            var byteLength = reader.ReadVarUInt32();
            var startingOffset = reader.Offset;

            var locals = new Local[reader.ReadVarUInt32()];
            for (var localIndex = 0; localIndex < locals.Length; localIndex++)
                locals[localIndex] = new Local(reader);

            var il = ((MethodBuilder)internalFunctions[importedFunctions + functionBodyIndex]).GetILGenerator();

            context.Reset(
                il,
                signature,
                [
                    .. signature.RawParameterTypes,
                    .. locals
                    .SelectMany(local => Enumerable.Range(0, checked((int)local.Count)).Select(_ => local.Type))
,
                ]);

            foreach (var local in locals.SelectMany(local => Enumerable.Range(0, checked((int)local.Count)).Select(_ => local.Type)))
            {
                il.DeclareLocal(local.ToSystemType());
            }

            foreach (var instruction in Instruction.Parse(reader))
            {
                instruction.Compile(context);
                context.Previous = instruction.OpCode;
            }

            if (reader.Offset - startingOffset != byteLength)
                throw new ModuleLoadException($"Instruction sequence reader ended after readering {reader.Offset - startingOffset} characters, expected {byteLength}.", reader.Offset);
        }
    }

    static uint SectionData(Reader reader, CompilationContext context, ILGenerator instanceConstructorIL, TypeBuilder exportsBuilder)
    {
        var count = reader.ReadVarUInt32();

        context.Reset(
            instanceConstructorIL,
            Signature.Empty,
            Signature.Empty.RawParameterTypes
            );
        var block = new Instructions.Block(BlockType.Int32);

        var address = instanceConstructorIL.DeclareLocal(typeof(uint));

        for (var i = 0; i < count; i++)
        {
            var startingOffset = reader.Offset;
            var kind = reader.ReadVarUInt32();
            if (kind is not 0 and not 1 and not 2)
                throw new ModuleLoadException($"Data segment kind of {kind} is not supported.", startingOffset);

            if (kind == 1)
            {
                //A passive segment is not written to a memory.  Only instructions reach it, so one that none refers to
                //is not kept, and neither is an empty one: the field that stays null stands for no bytes as well.
                var passive = reader.ReadBytes(reader.ReadVarUInt32());
                if (passive.Length == 0 || !context.DataSegments.TryGetValue((uint)i, out var segment))
                    continue;

                instanceConstructorIL.Emit(OpCodes.Ldarg_0);
                instanceConstructorIL.Emit(OpCodes.Ldc_I4, passive.Length);
                instanceConstructorIL.Emit(OpCodes.Newarr, typeof(byte));
                instanceConstructorIL.Emit(OpCodes.Stfld, segment);

                instanceConstructorIL.Emit(OpCodes.Ldarg_0);
                instanceConstructorIL.Emit(OpCodes.Ldfld, segment);
                instanceConstructorIL.Emit(OpCodes.Ldc_I4_0);
                instanceConstructorIL.Emit(OpCodes.Ldelema, typeof(byte));
                instanceConstructorIL.Emit(OpCodes.Ldsflda, DefineData(exportsBuilder, i, passive));
                instanceConstructorIL.Emit(OpCodes.Ldc_I4, passive.Length);
                instanceConstructorIL.Emit(OpCodes.Unaligned, (byte)1);
                instanceConstructorIL.Emit(OpCodes.Cpblk);
                continue;
            }

            var index = kind == 0 ? 0 : reader.ReadVarUInt32(); // NOTE: index implicitly 0 for kind 0.
            if (index >= context.Memories.Count)
                throw new ModuleLoadException($"Data memory index of {index} is greater than the number of memories {context.Memories.Count}.", startingOffset);
            var memory = context.Memories[(int)index];

            block.Compile(context); //Prevents "end" instruction of the initializer expression from becoming a return.
            foreach (var instruction in Instruction.ParseInitializerExpression(reader))
            {
                instruction.Compile(context);
                context.Previous = instruction.OpCode;
            }
            context.Stack.Pop();
            context.BlockContexts.Remove(context.Depth.Count);
            instanceConstructorIL.Emit(OpCodes.Stloc, address);

            var data = reader.ReadBytes(reader.ReadVarUInt32());

            if (data.Length == 0)
            {
                //Nothing to copy, but the segment still has to start within the memory.
                var startsWithinMemory = instanceConstructorIL.DefineLabel();
                instanceConstructorIL.Emit(OpCodes.Ldloc, address);
                instanceConstructorIL.Emit(OpCodes.Ldarg_0);
                instanceConstructorIL.Emit(OpCodes.Ldfld, memory);
                instanceConstructorIL.Emit(OpCodes.Call, UnmanagedMemory.SizeGetter);
                instanceConstructorIL.Emit(OpCodes.Ble_Un, startsWithinMemory);
                instanceConstructorIL.Emit(OpCodes.Ldloc, address);
                instanceConstructorIL.Emit(OpCodes.Ldc_I4_0);
                instanceConstructorIL.Emit(OpCodes.Newobj, typeof(MemoryAccessOutOfRangeException).GetTypeInfo().DeclaredConstructors.First(c => c.GetParameters().Length == 2));
                instanceConstructorIL.Emit(OpCodes.Throw);
                instanceConstructorIL.MarkLabel(startsWithinMemory);
                continue;
            }

            //Ensure sufficient memory is allocated, error if max is exceeded.
            instanceConstructorIL.Emit(OpCodes.Ldloc, address);
            instanceConstructorIL.Emit(OpCodes.Ldc_I4, data.Length - 1);
            instanceConstructorIL.Emit(OpCodes.Add_Ovf_Un);

            instanceConstructorIL.Emit(OpCodes.Ldarg_0);
            instanceConstructorIL.Emit(OpCodes.Ldfld, memory);

            instanceConstructorIL.Emit(OpCodes.Call, context[HelperMethod.RangeCheck8, Instructions.MemoryImmediateInstruction.CreateRangeCheck]);
            instanceConstructorIL.Emit(OpCodes.Pop);

            var field = DefineData(exportsBuilder, i, data);

            instanceConstructorIL.Emit(OpCodes.Ldarg_0);
            instanceConstructorIL.Emit(OpCodes.Ldfld, memory);
            instanceConstructorIL.Emit(OpCodes.Call, UnmanagedMemory.StartGetter);
            instanceConstructorIL.Emit(OpCodes.Ldloc, address);
            instanceConstructorIL.Emit(OpCodes.Conv_I);
            instanceConstructorIL.Emit(OpCodes.Add_Ovf_Un);

            instanceConstructorIL.Emit(OpCodes.Ldsflda, field);

            instanceConstructorIL.Emit(OpCodes.Ldc_I4, data.Length);

            instanceConstructorIL.Emit(OpCodes.Cpblk);
        }

        return count;
    }

    static FieldBuilder DefineData(TypeBuilder exportsBuilder, int index, byte[] data)
    {
        if (data.Length > 0x3f0000) //Limitation of DefineInitializedData, can be corrected by splitting the data.
            throw new NotSupportedException($"Data segment {index} is length {data.Length}, exceeding the current implementation limit of 4128768.");

        return exportsBuilder.DefineInitializedData($"☣ Data {index}", data, FieldAttributes.Assembly | FieldAttributes.InitOnly);
    }

    /// <summary>
    /// Rejects the memory sizes that the specification rules out, whether or not they could be allocated.
    /// </summary>
    static void ValidateMemoryLimits(uint minimum, uint? maximum, long offset)
    {
        const uint maximumPages = 65536; // 4GiB, the whole of a 32-bit address space.

        if (minimum > maximumPages || maximum > maximumPages)
            throw new ModuleLoadException($"Memory size must be at most {maximumPages} pages (4GiB).", offset);

        if (minimum > maximum)
            throw new ModuleLoadException($"Memory size minimum of {minimum} pages must not be greater than its maximum of {maximum}.", offset);
    }

    static FieldBuilder CreateFunctionTableField(TypeBuilder exportsBuilder, int index)
    {
        return exportsBuilder.DefineField(index == 0 ? "☣ FunctionTable" : $"☣ FunctionTable {index}", typeof(FunctionTable), FieldAttributes.Private | FieldAttributes.InitOnly);
    }

    static FieldBuilder CreateMemoryField(TypeBuilder exportsBuilder, int index)
    {
        return exportsBuilder.DefineField(index == 0 ? "☣ Memory" : $"☣ Memory {index}", typeof(UnmanagedMemory), PrivateReadonlyField);
    }
}
