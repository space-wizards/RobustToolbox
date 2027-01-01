using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Threading.Tasks;
using ILVerify;
using Robust.Shared.Log;
using Robust.Shared.Utility;

// psst
// You know ECMA-335 right? The specification for the CLI that .NET runs on?
// Yeah, you need it to understand a lot of this code. So get a copy.
// You know the cool thing?
// ISO has a version that has correct PDF metadata so there's an actual table of contents.
// Right here: https://standards.iso.org/ittf/PubliclyAvailableStandards/c058046_ISO_IEC_23271_2012(E).zip

namespace Robust.Shared.ContentPack
{
    /// <summary>
    ///     Manages the type white/black list of types and namespaces, and verifies assemblies against them.
    /// </summary>
    internal sealed partial class AssemblyTypeChecker
    {
        // Used to be in Sandbox.yml, moved out of there to facilitate faster loading.
        private const string SystemAssemblyName = "System.Runtime";

        /// <summary>
        ///     Completely disables type checking, allowing everything.
        /// </summary>
        public bool DisableTypeCheck { get; init; }

        public DumpFlags Dump { get; init; } = DumpFlags.None;
        public bool VerifyIL { get; init; } = true;
        public string[]? EngineModuleDirectories;

        private bool WouldNoOp => Dump == DumpFlags.None && DisableTypeCheck && !VerifyIL;

        // Necessary for loads with launcher loader.
        public Func<string, Stream?>? ExtraRobustLoader { get; init; }
        private readonly ISawmill _sawmill;
        private readonly Task<SandboxConfig> _config;

        public AssemblyTypeChecker(ISawmill sawmill)
        {
            _sawmill = sawmill;
            // Config is huge and YAML is slow so config loading is delayed.
            // This means we can parallelize config loading with IL verification
            // (first time we need the config is when we print verifier errors).
            _config = Task.Run(() => LoadConfig(sawmill));
        }

        internal Resolver CreateResolver(IReadOnlyDictionary<string, byte[]>? modules = null)
        {
            var dotnetDir = Path.GetDirectoryName(typeof(int).Assembly.Location)!;
            var ourPath = typeof(AssemblyTypeChecker).Assembly.Location;
            var loadDirs = new List<string> { dotnetDir };

            if (string.IsNullOrEmpty(ourPath))
            {
                _sawmill.Debug("Robust directory not available");
            }
            else
            {
                loadDirs.Add(Path.GetDirectoryName(ourPath)!);
            }

            if (EngineModuleDirectories != null)
            {
                foreach (var moduleDir in EngineModuleDirectories)
                {
                    _sawmill.Debug("Adding engine module directory: {ModuleDirectory}", moduleDir);
                    loadDirs.Add(moduleDir);
                }
            }

            return new Resolver(
                this,
                loadDirs.ToArray(),
                modules
            );
        }

        /// <summary>
        ///     Check the assembly for any illegal types. Any types not on the white list
        ///     will cause the assembly to be rejected.
        /// </summary>
        /// <param name="assembly">Assembly to load.</param>
        /// <returns></returns>
        public bool CheckAssembly(Stream assembly)
        {
            using var resolver = CreateResolver();

            return CheckAssembly(assembly, resolver);
        }

        /// <summary>
        ///     Check the assembly for any illegal types. Any types not on the white list
        ///     will cause the assembly to be rejected.
        /// </summary>
        /// <param name="assembly">Assembly to load.</param>
        /// <returns></returns>
        public bool CheckAssembly(Stream assembly, Resolver resolver)
        {
            if (WouldNoOp)
            {
                // This method is a no-op in this case so don't bother
                return true;
            }

            _sawmill.Debug("Checking assembly...");
            var fullStopwatch = Stopwatch.StartNew();

            using var peReader = ModLoader.MakePEReader(assembly, leaveOpen: true, PEStreamOptions.PrefetchEntireImage);
            var reader = peReader.GetMetadataReader();

            var asmName = reader.GetString(reader.GetAssemblyDefinition().Name);

            if (peReader.PEHeaders.CorHeader?.ManagedNativeHeaderDirectory is {Size: not 0})
            {
                _sawmill.Error($"Assembly {asmName} contains native code.");
                return false;
            }

#pragma warning disable RA0004
            var loadedConfig = _config.Result;
#pragma warning restore RA0004

            if (!loadedConfig.AllowedAssemblyPrefixes.Any(allowedNamePrefix => asmName.StartsWith(allowedNamePrefix, StringComparison.Ordinal)))
            {
                _sawmill.Error($"Assembly name '{asmName}' is not allowed for a content assembly");
                return false;
            }

            if (VerifyIL)
            {
                if (!DoVerifyIL(asmName, resolver, peReader, reader))
                {
                    return false;
                }
            }

            var errors = new ConcurrentBag<SandboxError>();

            var types = GetReferencedTypes(reader, errors);
            var members = GetReferencedMembers(reader, errors);
            var inherited = GetExternalInheritedTypes(reader, errors);
            _sawmill.Debug($"References loaded... {fullStopwatch.ElapsedMilliseconds}ms");

            if ((Dump & DumpFlags.Types) != 0)
            {
                foreach (var (_, mType) in types)
                {
                    _sawmill.Debug($"RefType: {mType}");
                }
            }

            if ((Dump & DumpFlags.Members) != 0)
            {
                foreach (var (_, memberRef) in members)
                {
                    _sawmill.Debug($"RefMember: {memberRef}");
                }
            }

            if ((Dump & DumpFlags.Inheritance) != 0)
            {
                foreach (var (name, baseType, interfaces) in inherited)
                {
                    _sawmill.Debug($"Inherit: {name} -> {baseType}");
                    foreach (var @interface in interfaces)
                    {
                        _sawmill.Debug($"  Interface: {@interface}");
                    }
                }
            }

            if (DisableTypeCheck)
            {
                return true;
            }

            CheckNotContentImplementable(reader, resolver, errors);

            var badRefs = new ConcurrentBag<EntityHandle>();

            CheckBlockedMembers(loadedConfig, members, errors, badRefs);

            // We still do explicit type reference scanning, even though the actual whitelists work with raw members.
            // This is so that we can simplify handling of generic type specifications during member checking:
            // we won't have to check that any types in their type arguments are whitelisted.
            foreach (var (handle, type) in types)
            {
                // The runtime matches attributes like UnsafeAccessor by name alone.
                if (type.Name.Contains('.') || !IsTypeAccessAllowed(loadedConfig, type, out _))
                {
                    errors.Add(new SandboxError($"Access to type not allowed: {type}"));
                    badRefs.Add(handle);
                }
            }

            _sawmill.Debug($"Types... {fullStopwatch.ElapsedMilliseconds}ms");

            CheckInheritance(loadedConfig, inherited, errors);

            _sawmill.Debug($"Inheritance... {fullStopwatch.ElapsedMilliseconds}ms");

            CheckNoUnmanagedMethodDefs(reader, errors);

            _sawmill.Debug($"Unmanaged methods... {fullStopwatch.ElapsedMilliseconds}ms");

            CheckNoTypeAbuse(reader, errors);

            _sawmill.Debug($"Type abuse... {fullStopwatch.ElapsedMilliseconds}ms");

            CheckDefinedNamespaces(loadedConfig, reader, errors);

            _sawmill.Debug($"Defined namespaces... {fullStopwatch.ElapsedMilliseconds}ms");

            CheckMemberReferences(loadedConfig, members, errors, badRefs, reader, resolver);

            CheckInitOnlyWrites(peReader, reader, members, resolver, errors);

            CheckReadOnlyRefs(peReader, reader, members, resolver, errors);

            _sawmill.Debug($"Readonly references... {fullStopwatch.ElapsedMilliseconds}ms");

            foreach (var error in errors)
            {
                _sawmill.Error($"Sandbox violation: {error.Message}");
            }

#if TOOLS
            if (!badRefs.IsEmpty)
            {
                _sawmill.Info("Started search for originator of bad references...");

                ReportBadReferences(peReader, reader, badRefs);
            }
#endif

            _sawmill.Debug($"Checked assembly in {fullStopwatch.ElapsedMilliseconds}ms");

            return errors.IsEmpty;
        }

        private bool DoVerifyIL(
            string name,
            IResolver resolver,
            PEReader peReader,
            MetadataReader reader)
        {
            _sawmill.Debug($"{name}: Verifying IL...");
            var sw = Stopwatch.StartNew();
            var bag = new ConcurrentBag<VerifyError>();
            var partitioner = Partitioner.Create(reader.TypeDefinitions);

            Parallel.ForEach(partitioner.GetPartitions(Environment.ProcessorCount), handle =>
            {
                var ver = new Verifier(resolver);
                ver.SetSystemModuleName(new AssemblyNameInfo(SystemAssemblyName));
                while (handle.MoveNext())
                {
                    var results = ver.Verify(peReader, handle.Current, verifyMethods: true).ToArray();
                    if (results.Length == 0)
                        continue;

#pragma warning disable RA0004
                    var allowedErrors = _config.Result.AllowedVerifierErrors;
#pragma warning restore RA0004

                    var reverify = new HashSet<MethodDefinitionHandle>();
                    foreach (var result in results)
                    {
                        if (!result.Method.IsNil && allowedErrors.Contains(result.Code))
                            reverify.Add(result.Method);
                    }

                    foreach (var result in results)
                    {
                        if (result.Method.IsNil ? allowedErrors.Contains(result.Code) : reverify.Contains(result.Method))
                            continue;

                        var message = result.Args == null ? result.Message : string.Format(result.Message, result.Args);
                        bag.Add(new VerifyError(message, result.Method, result.Type, result.ErrorArguments));
                    }

                    // These methods have only been partially verified.
                    foreach (var method in reverify)
                    {
                        foreach (var result in MethodReverifier.Verify(ver, peReader, method, allowedErrors))
                        {
                            bag.Add(result);
                        }
                    }
                }
            });

            var verifyErrors = false;
            foreach (var res in bag)
            {
                var msg = $"{name}: ILVerify: {res.Message}";

                try
                {
                    if (!res.Method.IsNil)
                    {
                        var method = reader.GetMethodDefinition(res.Method);
                        var methodName = FormatMethodName(reader, method);

                        msg = $"{msg}, method: {methodName}";
                    }

                    if (!res.Type.IsNil)
                    {
                        var type = GetTypeFromDefinition(reader, res.Type);
                        msg = $"{msg}, type: {type}";
                    }

                    if (res.ErrorArguments == null)
                    {
                        msg += " (null ErrorArguments)";
                    }
                    else
                    {
                        foreach (var argument in res.ErrorArguments)
                        {
                            if (argument.Name == "Token" && argument.Value is int token)
                                msg = $"{msg}, {argument.Name} 0x{token:X8}";
                            else if (argument.Name == "Offset" && argument.Value is int offset)
                                msg = $"{msg}, {argument.Name} IL_{offset:X4}";
                            else
                                msg = $"{msg}, {argument.Name} {argument.Value}";
                        }
                    }
                }
                catch (UnsupportedMetadataException e)
                {
                    _sawmill.Error($"{e}");
                }

                verifyErrors = true;
                _sawmill.Error(msg);

                if (!res.Method.IsNil)
                    PrintCompilerGeneratedMethodUsage(peReader, reader, res.Method);
            }

            _sawmill.Debug($"{name}: Verified IL in {sw.Elapsed.TotalMilliseconds}ms");

            if (verifyErrors)
            {
                return false;
            }

            return true;
        }

        private void PrintCompilerGeneratedMethodUsage(
            PEReader peReader,
            MetadataReader reader,
            MethodDefinitionHandle method)
        {
#if TOOLS
            var methodDef = reader.GetMethodDefinition(method);
            var type = GetTypeFromDefinition(reader, methodDef.GetDeclaringType());

            if (!type.Name.Contains('<'))
                return;

            _sawmill.Error("Hint: method is compiler-generated. Check for params collections and/or collection expressions:");

            ReportBadReferences(peReader, reader, [method]);
#endif
        }

        private static string FormatMethodName(MetadataReader reader, MethodDefinition method)
        {
            var methodSig = method.DecodeSignature(new TypeProvider(), 0);
            var type = GetTypeFromDefinition(reader, method.GetDeclaringType());

            return
                $"{methodSig.ReturnType} {type}.{reader.GetString(method.Name)}({string.Join(", ", methodSig.ParameterTypes)})";
        }

        [SuppressMessage("ReSharper", "BitwiseOperatorOnEnumWithoutFlags")]
        private static void CheckNoUnmanagedMethodDefs(MetadataReader reader, ConcurrentBag<SandboxError> errors)
        {
            foreach (var methodDefHandle in reader.MethodDefinitions)
            {
                var methodDef = reader.GetMethodDefinition(methodDefHandle);
                var implAttr = methodDef.ImplAttributes;
                var attr = methodDef.Attributes;

                if ((implAttr & MethodImplAttributes.Unmanaged) != 0 ||
                    (implAttr & MethodImplAttributes.CodeTypeMask) is not (MethodImplAttributes.IL
                    or MethodImplAttributes.Runtime))
                {
                    var err = $"Method has illegal MethodImplAttributes: {FormatMethodName(reader, methodDef)}";
                    errors.Add(new SandboxError(err));
                }

                if ((attr & (MethodAttributes.PinvokeImpl | MethodAttributes.UnmanagedExport)) != 0)
                {
                    var err = $"Method has illegal MethodAttributes: {FormatMethodName(reader, methodDef)}";
                    errors.Add(new SandboxError(err));
                }
            }
        }

        private static void CheckNoTypeAbuse(MetadataReader reader, ConcurrentBag<SandboxError> errors)
        {
            foreach (var typeDefHandle in reader.TypeDefinitions)
            {
                var typeDef = reader.GetTypeDefinition(typeDefHandle);
                if ((typeDef.Attributes & TypeAttributes.ExplicitLayout) != 0)
                {
                    // The C# compiler emits explicit layout types for some array init logic. These have no fields.
                    // Only ban explicit layout if it has fields.

                    var type = GetTypeFromDefinition(reader, typeDefHandle);

                    if (typeDef.GetFields().Count > 0)
                    {
                        var err = $"Explicit layout type {type} may not have fields.";
                        errors.Add(new SandboxError(err));
                    }
                }
            }

            // ILVerify does not track the lifetime of refs stored in these, so they can outlive the stack they point to.
            var provider = new TypeProvider();
            foreach (var fieldHandle in reader.FieldDefinitions)
            {
                var field = reader.GetFieldDefinition(fieldHandle);
                var fieldType = field.DecodeSignature(provider, 0);
                if (IsByRef(fieldType) || IsTypedReference(fieldType))
                {
                    var type = GetTypeFromDefinition(reader, field.GetDeclaringType());
                    errors.Add(new SandboxError($"Ref fields are not allowed: {type}.{reader.GetString(field.Name)}"));
                }
            }

            foreach (var methodHandle in reader.MethodDefinitions)
            {
                var method = reader.GetMethodDefinition(methodHandle);
                var signature = method.DecodeSignature(provider, 0);
                if (IsTypedReference(signature.ReturnType) || signature.ParameterTypes.Any(IsTypedReference))
                    errors.Add(new SandboxError($"TypedReference is not allowed: {FormatMethodName(reader, method)}"));
            }
        }

        private static bool IsByRef(MType type)
        {
            return type switch
            {
                MTypeByRef => true,
                MTypeModified modified => IsByRef(modified.UnmodifiedType),
                _ => false
            };
        }

        private static bool IsTypedReference(MType type)
        {
            return type switch
            {
                MTypePrimitive primitive => primitive.TypeCode == PrimitiveTypeCode.TypedReference,
                MTypeByRef byRef => IsTypedReference(byRef.ElementType),
                MTypeModified modified => IsTypedReference(modified.UnmodifiedType),
                _ => false
            };
        }

        /// <summary>
        /// Find types that are defined in a namespace that is not whitelisted.
        /// </summary>
        /// <remarks>
        /// The ""/string.empty namespace will match exactly to the global namespace and none others.
        /// </remarks>
        private static void CheckDefinedNamespaces(
            SandboxConfig sandboxConfig,
            MetadataReader reader,
            ConcurrentBag<SandboxError> errors)
        {
            foreach (var typeDefHandle in reader.TypeDefinitions)
            {
                var typeDef = reader.GetTypeDefinition(typeDefHandle);

                var ns = reader.GetString(typeDef.Namespace);
                var name = reader.GetString(typeDef.Name);

                // A dotted name is indistinguishable from a namespace to the runtime.
                // Compiler-generated names can contain dots, but always start with '<'.
                if (name.Contains('.') && !name.StartsWith('<'))
                {
                    var type = GetTypeFromDefinition(reader, typeDefHandle);
                    errors.Add(new SandboxError($"Type names may not contain dots: {type}"));
                }

                if (typeDef.IsNested)
                {
                    if (ns.Length != 0)
                    {
                        var type = GetTypeFromDefinition(reader, typeDefHandle);
                        errors.Add(new SandboxError($"Nested types may not have a namespace: {ns}, {type}"));
                    }

                    continue;
                }

                var allowed = false;
                foreach (var allowedNamespace in sandboxConfig.AllowedDefinedNamespaces)
                {
                    // "" is the global namespace, not a prefix
                    var matches = allowedNamespace.Length == 0
                        ? ns.Length == 0
                        : ns.StartsWith(allowedNamespace, StringComparison.Ordinal);

                    if (matches)
                    {
                        allowed = true;
                        break;
                    }
                }

                if (!allowed)
                {
                    var type = GetTypeFromDefinition(reader, typeDefHandle);
                    errors.Add(new SandboxError($"Defining types outside of content namespaces is not allowed: {type}"));
                }
            }
        }

        private void CheckMemberReferences(
            SandboxConfig sandboxConfig,
            List<(MemberReferenceHandle handle, MMemberRef parsed)> members,
            ConcurrentBag<SandboxError> errors,
            ConcurrentBag<EntityHandle> badReferences,
            MetadataReader reader,
            IResolver resolver)
        {
            var typeDefResolver = new TypeDefResolver(resolver);

            Parallel.ForEach(members, entry =>
            {
                var (handle, memberRef) = entry;
                MType baseType = memberRef.ParentType;
                while (!(baseType is MTypeReferenced))
                {
                    switch (baseType)
                    {
                        case MTypeGeneric generic:
                        {
                            baseType = generic.GenericType;

                            break;
                        }
                        case MTypeWackyArray:
                        {
                            // The runtime provides exactly these members on multi-dimensional arrays.
                            // See II.14.2 in ECMA-335. Anything else would resolve to an inherited
                            // System.Array member, which has its own whitelist entry.
                            if (memberRef is MMemberRefMethod { Name: "Get" or "Set" or "Address" or ".ctor" })
                                return;

                            errors.Add(new SandboxError($"Access to array member not allowed: {memberRef}"));
                            badReferences.Add(handle);
                            return;
                        }
                        case MTypeDefined:
                        {
                            // A member of a type defined by content. It must actually be declared on that type:
                            // otherwise the runtime would resolve it to a member inherited from a base type
                            // (e.g. MyDelegate::CreateDelegate -> System.Delegate.CreateDelegate), skipping
                            // the whitelist entirely.
                            var parent = reader.GetMemberReference(handle).Parent;
                            if (TryGetContentTypeDef(reader, parent, out var typeDef)
                                && TypeDeclaresMember(reader, typeDef, memberRef))
                            {
                                return;
                            }

                            errors.Add(new SandboxError(
                                $"Member reference is not declared on the referenced content type: {memberRef}"));
                            badReferences.Add(handle);
                            return;
                        }
                        default:
                        {
                            errors.Add(new SandboxError($"Unsupported member reference parent: {memberRef}"));
                            badReferences.Add(handle);
                            return;
                        }
                    }
                }

                var baseTypeReferenced = (MTypeReferenced) baseType;

                if (!IsTypeAccessAllowed(sandboxConfig, baseTypeReferenced, out var typeCfg))
                {
                    // Technically this error isn't necessary since we have an earlier pass
                    // checking all referenced types. That should have caught this
                    // We still need the typeCfg so that's why we're checking. Might as well.
                    errors.Add(new SandboxError($"Access to type not allowed: {baseTypeReferenced}"));
                    return;
                }

                if (typeCfg.All)
                {
                    // Fully whitelisted for the type, but only for members the type itself declares.
                    // Otherwise "System.Action::CreateDelegate(...)" would reach the blocked
                    // System.Delegate.CreateDelegate, which the runtime finds by walking up the base types.
                    if (!typeDefResolver.TryResolve(baseTypeReferenced, out var declReader, out var declType))
                    {
                        errors.Add(new SandboxError(
                            $"Unable to resolve type to check member reference: {memberRef}"));
                        badReferences.Add(handle);
                        return;
                    }

                    if (!TypeDeclaresMember(declReader, declType, memberRef))
                    {
                        errors.Add(new SandboxError(
                            $"Member reference is not declared on the referenced type: {memberRef}"));
                        badReferences.Add(handle);
                    }

                    return;
                }

                switch (memberRef)
                {
                    case MMemberRefField mMemberRefField:
                    {
                        foreach (var field in typeCfg.FieldsParsed)
                        {
                            if (field.Name == mMemberRefField.Name &&
                                mMemberRefField.FieldType.WhitelistEquals(field.FieldType))
                            {
                                return; // Found
                            }
                        }

                        errors.Add(new SandboxError($"Access to field not allowed: {mMemberRefField}"));
                        badReferences.Add(handle);
                        break;
                    }
                    case MMemberRefMethod mMemberRefMethod:
                        foreach (var parsed in typeCfg.MethodsParsed)
                        {
                            if (parsed.Name == mMemberRefMethod.Name &&
                                mMemberRefMethod.ReturnType.WhitelistEquals(parsed.ReturnType) &&
                                mMemberRefMethod.ParameterTypes.Length == parsed.ParameterTypes.Length &&
                                mMemberRefMethod.GenericParameterCount == parsed.GenericParameterCount)
                            {
                                for (var i = 0; i < mMemberRefMethod.ParameterTypes.Length; i++)
                                {
                                    var a = mMemberRefMethod.ParameterTypes[i];
                                    var b = parsed.ParameterTypes[i];

                                    if (!a.WhitelistEquals(b))
                                    {
                                        goto paramMismatch;
                                    }
                                }

                                return; // Found
                            }

                            paramMismatch: ;
                        }

                        errors.Add(new SandboxError($"Access to method not allowed: {mMemberRefMethod}"));
                        badReferences.Add(handle);
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(memberRef));
                }
            });
        }

        private void CheckInheritance(
            SandboxConfig sandboxConfig,
            List<(MType type, MType? parent, ArraySegment<MType> interfaceImpls)> inherited,
            ConcurrentBag<SandboxError> errors)
        {
            // This inheritance whitelisting primarily serves to avoid content doing funny stuff
            // by e.g. inheriting Type.
            foreach (var (type, baseType, interfaces) in inherited)
            {
                if (baseType != null && !CanInherit(baseType))
                {
                    errors.Add(new SandboxError($"Inheriting of type not allowed: {baseType} (by {type})"));
                }

                foreach (var @interface in interfaces)
                {
                    if (!CanInherit(@interface))
                    {
                        errors.Add(new SandboxError($"Implementing of interface not allowed: {@interface} (by {type})"));
                    }
                }

                bool CanInherit(MType inheritType)
                {
                    var realBaseType = inheritType switch
                    {
                        MTypeGeneric generic => generic.GenericType as MTypeReferenced,
                        MTypeReferenced referenced => referenced,
                        _ => null
                    };

                    if (realBaseType == null || !IsTypeAccessAllowed(sandboxConfig, realBaseType, out var cfg))
                    {
                        return false;
                    }

                    return cfg.Inherit != InheritMode.Block && (cfg.Inherit == InheritMode.Allow || cfg.All);
                }
            }
        }

        private bool IsTypeAccessAllowed(SandboxConfig sandboxConfig, MTypeReferenced type,
            [NotNullWhen(true)] out TypeConfig? cfg)
        {
            if (type.Namespace == null)
            {
                if (type.ResolutionScope is MResScopeType parentType)
                {
                    if (!IsTypeAccessAllowed(sandboxConfig, (MTypeReferenced) parentType.Type, out var parentCfg))
                    {
                        cfg = null;
                        return false;
                    }

                    if (parentCfg.All)
                    {
                        // Enclosing type is namespace-whitelisted so we don't have to check anything else.
                        cfg = TypeConfig.DefaultAll;
                        return true;
                    }

                    // Found enclosing type, checking if we are allowed to access this nested type.
                    // Also pass it up in case of multiple nested types.
                    if (parentCfg.NestedTypes != null && parentCfg.NestedTypes.TryGetValue(type.Name, out cfg))
                    {
                        return true;
                    }

                    cfg = null;
                    return false;
                }

                // Types without namespaces or nesting parent are not allowed at all.
                cfg = null;
                return false;
            }

            // Check if in whitelisted namespaces.
            foreach (var whNamespace in sandboxConfig.WhitelistedNamespaces)
            {
                if (type.Namespace.StartsWith(whNamespace, StringComparison.Ordinal))
                {
                    cfg = TypeConfig.DefaultAll;
                    return true;
                }
            }

            if (!sandboxConfig.Types.TryGetValue(type.Namespace, out var nsDict))
            {
                cfg = null;
                return false;
            }

            return nsDict.TryGetValue(type.Name, out cfg);
        }

        private List<(TypeReferenceHandle handle, MTypeReferenced parsed)> GetReferencedTypes(MetadataReader reader, ConcurrentBag<SandboxError> errors)
        {
            return reader.TypeReferences.Select(typeRefHandle =>
                {
                    try
                    {
                        return (typeRefHandle, ParseTypeReference(reader, typeRefHandle));
                    }
                    catch (UnsupportedMetadataException e)
                    {
                        errors.Add(new SandboxError(e));
                        return default;
                    }
                })
                .Where(p => p.Item2 != null)
                .ToList()!;
        }

        private List<(MemberReferenceHandle handle, MMemberRef parsed)> GetReferencedMembers(MetadataReader reader, ConcurrentBag<SandboxError> errors)
        {
            return reader.MemberReferences.AsParallel()
                .Select(memRefHandle =>
                {
                    var memRef = reader.GetMemberReference(memRefHandle);
                    var memName = reader.GetString(memRef.Name);
                    MType parent;
                    switch (memRef.Parent.Kind)
                    {
                        // See II.22.25 in ECMA-335.
                        case HandleKind.TypeReference:
                        {
                            // Regular type reference.
                            try
                            {
                                parent = ParseTypeReference(reader, (TypeReferenceHandle) memRef.Parent);
                            }
                            catch (UnsupportedMetadataException u)
                            {
                                errors.Add(new SandboxError(u));
                                return default;
                            }

                            break;
                        }
                        case HandleKind.TypeDefinition:
                        {
                            try
                            {
                                parent = GetTypeFromDefinition(reader, (TypeDefinitionHandle) memRef.Parent);
                            }
                            catch (UnsupportedMetadataException u)
                            {
                                errors.Add(new SandboxError(u));
                                return default;
                            }

                            break;
                        }
                        case HandleKind.TypeSpecification:
                        {
                            var typeSpec = reader.GetTypeSpecification((TypeSpecificationHandle) memRef.Parent);
                            // Generic type reference.
                            var provider = new TypeProvider();
                            parent = typeSpec.DecodeSignature(provider, 0);

                            // Self-defined generic types (MethodSpec needs to point to a MemberRef) are kept:
                            // CheckMemberReferences verifies the member is really declared on that type.
                            break;
                        }
                        case HandleKind.ModuleReference:
                        {
                            errors.Add(new SandboxError(
                                $"Module global variables and methods are unsupported. Name: {memName}"));
                            return default;
                        }
                        case HandleKind.MethodDefinition:
                        {
                            errors.Add(new SandboxError($"Vararg calls are unsupported. Name: {memName}"));
                            return default;
                        }
                        default:
                        {
                            errors.Add(new SandboxError(
                                $"Unsupported member ref parent type: {memRef.Parent.Kind}. Name: {memName}"));
                            return default;
                        }
                    }

                    MMemberRef memberRef;

                    switch (memRef.GetKind())
                    {
                        case MemberReferenceKind.Method:
                        {
                            var sig = memRef.DecodeMethodSignature(new TypeProvider(), 0);

                            memberRef = new MMemberRefMethod(
                                parent,
                                memName,
                                sig.ReturnType,
                                sig.GenericParameterCount,
                                sig.ParameterTypes,
                                sig.Header);

                            break;
                        }
                        case MemberReferenceKind.Field:
                        {
                            var fieldType = memRef.DecodeFieldSignature(new TypeProvider(), 0);
                            memberRef = new MMemberRefField(parent, memName, fieldType);
                            break;
                        }
                        default:
                            throw new ArgumentOutOfRangeException();
                    }

                    return (memRefHandle, memberRef);
                })
                .Where(p => p.memberRef != null)
                .ToList()!;
        }

        private List<(MType type, MType? parent, ArraySegment<MType> interfaceImpls)> GetExternalInheritedTypes(
            MetadataReader reader,
            ConcurrentBag<SandboxError> errors)
        {
            var list = new List<(MType, MType?, ArraySegment<MType>)>();
            foreach (var typeDefHandle in reader.TypeDefinitions)
            {
                var typeDef = reader.GetTypeDefinition(typeDefHandle);
                ArraySegment<MType> interfaceImpls;
                MTypeDefined type = GetTypeFromDefinition(reader, typeDefHandle);

                ParseInheritType(type, typeDef.BaseType, out var parent);

                var interfaceImplsCollection = typeDef.GetInterfaceImplementations();
                if (interfaceImplsCollection.Count == 0)
                {
                    interfaceImpls = Array.Empty<MType>();
                }
                else
                {
                    interfaceImpls = new MType[interfaceImplsCollection.Count];
                    var i = 0;
                    foreach (var implHandle in interfaceImplsCollection)
                    {
                        var interfaceImpl = reader.GetInterfaceImplementation(implHandle);

                        if (ParseInheritType(type, interfaceImpl.Interface, out var implemented))
                        {
                            interfaceImpls[i++] = implemented;
                        }
                    }

                    interfaceImpls = interfaceImpls[..i];
                }

                if (parent != null || interfaceImpls.Count != 0)
                    list.Add((type, parent, interfaceImpls));
            }

            return list;


            bool ParseInheritType(MType ownerType, EntityHandle handle, [NotNullWhen(true)] out MType? type)
            {
                type = default;

                switch (handle.Kind)
                {
                    case HandleKind.TypeDefinition:
                        // Definition to type in same assembly, allowed without hassle.
                        return false;

                    case HandleKind.TypeReference:
                        // Regular type reference.
                        try
                        {
                            type = ParseTypeReference(reader, (TypeReferenceHandle) handle);
                            return true;
                        }
                        catch (UnsupportedMetadataException u)
                        {
                            errors.Add(new SandboxError(u));
                            return false;
                        }

                    case HandleKind.TypeSpecification:
                        var typeSpec = reader.GetTypeSpecification((TypeSpecificationHandle) handle);
                        // Generic type reference.
                        var provider = new TypeProvider();
                        type = typeSpec.DecodeSignature(provider, 0);

                        if (type.IsCoreTypeDefined())
                        {
                            // Ensure this isn't a self-defined type.
                            // This can happen due to generics.
                            type = null;
                            return false;
                        }

                        return true;

                    default:
                        errors.Add(new SandboxError(
                            $"Unsupported BaseType of kind {handle.Kind} on type {ownerType}"));
                        return false;
                }
            }
        }

        private sealed class SandboxError
        {
            public string Message;

            public SandboxError(string message)
            {
                Message = message;
            }

            public SandboxError(UnsupportedMetadataException ume) : this($"Unsupported metadata: {ume.Message}")
            {
            }
        }

        /// <exception href="UnsupportedMetadataException">
        ///     Thrown if the metadata does something funny we don't "support" like type forwarding.
        /// </exception>
        internal static MTypeReferenced ParseTypeReference(MetadataReader reader, TypeReferenceHandle handle)
        {
            var typeRef = reader.GetTypeReference(handle);
            var name = reader.GetString(typeRef.Name);
            var nameSpace = NilNullString(reader, typeRef.Namespace);
            MResScope resScope;

            // See II.22.38 in ECMA-335
            if (typeRef.ResolutionScope.IsNil)
            {
                throw new UnsupportedMetadataException(
                    $"Null resolution scope on type Name: {nameSpace}.{name}. This indicates exported/forwarded types");
            }

            switch (typeRef.ResolutionScope.Kind)
            {
                case HandleKind.AssemblyReference:
                {
                    // Different assembly.
                    var assemblyRef =
                        reader.GetAssemblyReference((AssemblyReferenceHandle) typeRef.ResolutionScope);
                    var assemblyName = reader.GetString(assemblyRef.Name);
                    resScope = new MResScopeAssembly(assemblyName);
                    break;
                }
                case HandleKind.TypeReference:
                {
                    // Nested type.
                    var enclosingType = ParseTypeReference(reader, (TypeReferenceHandle) typeRef.ResolutionScope);
                    resScope = new MResScopeType(enclosingType);
                    break;
                }
                case HandleKind.ModuleReference:
                {
                    // Same-assembly-different-module
                    throw new UnsupportedMetadataException(
                        $"Cross-module reference to type {nameSpace}.{name}. ");
                }
                default:
                    // Edge cases not handled:
                    // https://github.com/dotnet/runtime/blob/b2e5a89085fcd87e2fa9300b4bb00cd499c5845b/src/libraries/System.Reflection.Metadata/tests/Metadata/Decoding/DisassemblingTypeProvider.cs#L130-L132
                    throw new UnsupportedMetadataException(
                        $"TypeRef to {typeRef.ResolutionScope.Kind} for type {nameSpace}.{name}");
            }

            return new MTypeReferenced(resScope, name, nameSpace);
        }

        private sealed class UnsupportedMetadataException : Exception
        {
            public UnsupportedMetadataException()
            {
            }

            public UnsupportedMetadataException(string message) : base(message)
            {
            }

            public UnsupportedMetadataException(string message, Exception inner) : base(message, inner)
            {
            }
        }

        public bool CheckAssembly(string diskPath)
        {
            if (WouldNoOp)
            {
                // This method is a no-op in this case so don't bother
                return true;
            }

            using var file = File.OpenRead(diskPath);

            return CheckAssembly(file);
        }

        private static string? NilNullString(MetadataReader reader, StringHandle handle)
        {
            return handle.IsNil ? null : reader.GetString(handle);
        }

        internal sealed class Resolver : IResolver, IDisposable
        {
            private readonly ConcurrentDictionary<string, PEReader?> _dictionary = new();
            private readonly AssemblyTypeChecker _parent;
            private readonly string[] _diskLoadPaths;
            private readonly IReadOnlyDictionary<string, byte[]>? _modules;

            public Resolver(AssemblyTypeChecker parent, string[] diskLoadPaths, IReadOnlyDictionary<string, byte[]>? modules)
            {
                _parent = parent;
                _diskLoadPaths = diskLoadPaths;
                _modules = modules;
            }

            private PEReader? ResolveCore(string simpleName)
            {
                if (_modules is not null && _modules.TryGetValue(simpleName, out var module))
                    return ModLoader.MakePEReader(new MemoryStream(module, writable: false));

                var dllName = $"{simpleName}.dll";
                var extraStream = _parent.ExtraRobustLoader?.Invoke(dllName);
                if (extraStream != null)
                {
                    return ModLoader.MakePEReader(extraStream);
                }

                foreach (var diskLoadPath in _diskLoadPaths)
                {
                    var path = Path.Combine(diskLoadPath, dllName);

                    if (!FileHelper.TryOpenFileRead(path, out var fileStream))
                        continue;

                    return ModLoader.MakePEReader(fileStream);
                }

                return null;
            }

            public PEReader? ResolveAssembly(AssemblyNameInfo assemblyName)
            {
                return _dictionary.GetOrAdd(assemblyName.Name!, ResolveCore);
            }

            public PEReader? ResolveModule(AssemblyNameInfo referencingAssembly, string fileName)
            {
                throw new NotSupportedException();
            }

            public void Dispose()
            {
                foreach (var reader in _dictionary.Values)
                {
                    reader?.Dispose();
                }
            }
        }

        internal sealed class TypeProvider : ISignatureTypeProvider<MType, int>
        {
            public MType GetSZArrayType(MType elementType)
            {
                return new MTypeSZArray(elementType);
            }

            public MType GetArrayType(MType elementType, ArrayShape shape)
            {
                return new MTypeWackyArray(elementType, shape);
            }

            public MType GetByReferenceType(MType elementType)
            {
                return new MTypeByRef(elementType);
            }

            public MType GetGenericInstantiation(MType genericType, ImmutableArray<MType> typeArguments)
            {
                return new MTypeGeneric(genericType, typeArguments);
            }

            public MType GetPointerType(MType elementType)
            {
                return new MTypePointer(elementType);
            }

            public MType GetPrimitiveType(PrimitiveTypeCode typeCode)
            {
                return new MTypePrimitive(typeCode);
            }

            public MType GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
            {
                return AssemblyTypeChecker.GetTypeFromDefinition(reader, handle);
            }

            public MType GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
            {
                return ParseTypeReference(reader, handle);
            }

            public MType GetFunctionPointerType(MethodSignature<MType> signature)
            {
                throw new NotImplementedException();
            }

            public MType GetGenericMethodParameter(int genericContext, int index)
            {
                return new MTypeGenericMethodPlaceHolder(index);
            }

            public MType GetGenericTypeParameter(int genericContext, int index)
            {
                return new MTypeGenericTypePlaceHolder(index);
            }

            public MType GetModifiedType(MType modifier, MType unmodifiedType, bool isRequired)
            {
                return new MTypeModified(unmodifiedType, modifier, isRequired);
            }

            public MType GetPinnedType(MType elementType)
            {
                throw new NotImplementedException();
            }

            public MType GetTypeFromSpecification(MetadataReader reader, int genericContext,
                TypeSpecificationHandle handle,
                byte rawTypeKind)
            {
                return reader.GetTypeSpecification(handle).DecodeSignature(this, 0);
            }
        }

        private static MTypeDefined GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle)
        {
            var typeDef = reader.GetTypeDefinition(handle);
            var name = reader.GetString(typeDef.Name);
            var ns = NilNullString(reader, typeDef.Namespace);
            MTypeDefined? enclosing = null;
            if (typeDef.IsNested)
            {
                enclosing = GetTypeFromDefinition(reader, typeDef.GetDeclaringType());
            }

            return new MTypeDefined(name, ns, enclosing);
        }

        [Flags]
        public enum DumpFlags : byte
        {
            None = 0,
            Types = 1,
            Members = 2,
            Inheritance = 4,

            All = Types | Members | Inheritance
        }
    }
}
