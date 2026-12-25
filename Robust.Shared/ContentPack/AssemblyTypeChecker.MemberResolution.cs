using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Metadata;
using ILVerify;

namespace Robust.Shared.ContentPack
{
    internal sealed partial class AssemblyTypeChecker
    {
        // A MemberRef names a parent type, a member name and a signature. The runtime looks the member up on the
        // parent type and then on its base types. So a MemberRef can name a type that doesn't declare the member,
        // and still reach a member that is inherited from a base type the whitelist doesn't allow.
        // e.g. "System.Action::CreateDelegate(...)" resolves to the blocked System.Delegate.CreateDelegate.
        //
        // The C# compiler always emits the type that declares the member. So wherever the whitelist trusts a
        // parent type wholesale (All: True, whitelisted namespaces, content-defined types), we require the member
        // to be declared on that exact type.

        // You guys owe me 5000 years of redbull atp

        /// <summary>
        /// Returns true if <paramref name="typeDef"/> in <paramref name="reader"/> itself declares a member
        /// matching <paramref name="memberRef"/>'s name and signature. Inherited members do not count.
        /// </summary>
        private static bool TypeDeclaresMember(
            MetadataReader reader,
            TypeDefinitionHandle typeDef,
            MMemberRef memberRef)
        {
            var def = reader.GetTypeDefinition(typeDef);

            switch (memberRef)
            {
                case MMemberRefMethod method:
                    return TryFindDeclaredMethod(reader, typeDef, method, out _);
                case MMemberRefField field:
                {
                    var wantType = CanonType(field.FieldType);

                    foreach (var handle in def.GetFields())
                    {
                        var fieldDef = reader.GetFieldDefinition(handle);
                        if (!reader.StringComparer.Equals(fieldDef.Name, field.Name))
                            continue;

                        try
                        {
                            if (CanonType(fieldDef.DecodeSignature(new TypeProvider(), 0)) == wantType)
                                return true;
                        }
                        catch (Exception e) when (e is NotImplementedException or BadImageFormatException
                                                      or UnsupportedMetadataException)
                        {
                            // Can't be what was referenced.
                        }
                    }

                    return false;
                }
                default:
                    throw new ArgumentOutOfRangeException(nameof(memberRef));
            }
        }

        private static bool TryFindDeclaredMethod(
            MetadataReader reader,
            TypeDefinitionHandle typeDef,
            MMemberRefMethod method,
            out MethodDefinitionHandle definition)
        {
            var wantRet = CanonType(method.ReturnType);
            var wantParams = method.ParameterTypes.Select(CanonType).ToArray();

            foreach (var handle in reader.GetTypeDefinition(typeDef).GetMethods())
            {
                var methodDef = reader.GetMethodDefinition(handle);
                if (!reader.StringComparer.Equals(methodDef.Name, method.Name))
                    continue;

                MethodSignature<MType> sig;
                try
                {
                    sig = methodDef.DecodeSignature(new TypeProvider(), 0);
                }
                catch (Exception e) when (e is NotImplementedException or BadImageFormatException
                                              or UnsupportedMetadataException)
                {
                    // Something we can't represent (e.g. function pointers). Can't be what was referenced.
                    continue;
                }

                if (sig.Header.RawValue != method.Header.RawValue
                    || sig.GenericParameterCount != method.GenericParameterCount
                    || sig.ParameterTypes.Length != wantParams.Length
                    || CanonType(sig.ReturnType) != wantRet)
                {
                    continue;
                }

                var match = true;
                for (var i = 0; i < wantParams.Length; i++)
                {
                    if (CanonType(sig.ParameterTypes[i]) != wantParams[i])
                    {
                        match = false;
                        break;
                    }
                }

                if (match)
                {
                    definition = handle;
                    return true;
                }
            }

            definition = default;
            return false;
        }

        /// <summary>
        /// For a MemberRef parent inside the content assembly: the content type it refers to.
        /// Handles a plain TypeDef and a generic instantiation of a TypeDef.
        /// </summary>
        private static bool TryGetContentTypeDef(
            MetadataReader reader,
            EntityHandle parent,
            out TypeDefinitionHandle typeDef)
        {
            switch (parent.Kind)
            {
                case HandleKind.TypeDefinition:
                    typeDef = (TypeDefinitionHandle) parent;
                    return true;

                case HandleKind.TypeSpecification:
                {
                    var spec = reader.GetTypeSpecification((TypeSpecificationHandle) parent);
                    var blob = reader.GetBlobReader(spec.Signature);
                    if (blob.ReadSignatureTypeCode() == SignatureTypeCode.GenericTypeInstance)
                    {
                        // GENERICINST (CLASS | VALUETYPE) TypeDefOrRefOrSpecEncoded ...
                        blob.ReadSignatureTypeCode();
                        var genericType = blob.ReadTypeHandle();
                        if (genericType.Kind == HandleKind.TypeDefinition)
                        {
                            typeDef = (TypeDefinitionHandle) genericType;
                            return true;
                        }
                    }

                    break;
                }
            }

            typeDef = default;
            return false;
        }

        /// <summary>
        /// Canonical form of a type in a signature, for comparing signatures across modules.
        /// Ignores which assembly a type comes from (like the whitelist does), keeps everything else.
        /// </summary>
        private static string CanonType(MType type)
        {
            return type switch
            {
                MTypePrimitive p => p.TypeCode.ToString(),
                MTypeReferenced r => r.ResolutionScope is MResScopeType enclosing
                    ? $"{CanonType(enclosing.Type)}/{QualifiedName(r.Namespace, r.Name)}"
                    : QualifiedName(r.Namespace, r.Name),
                MTypeDefined d => d.Enclosing != null
                    ? $"{CanonType(d.Enclosing)}/{QualifiedName(d.Namespace, d.Name)}"
                    : QualifiedName(d.Namespace, d.Name),
                MTypeGeneric g => $"{CanonType(g.GenericType)}<{string.Join(",", g.TypeArguments.Select(CanonType))}>",
                MTypeSZArray a => $"{CanonType(a.ElementType)}[]",
                MTypeWackyArray a =>
                    $"{CanonType(a.ElementType)}[{a.Shape.Rank};{string.Join(",", a.Shape.Sizes)};{string.Join(",", a.Shape.LowerBounds)}]",
                MTypeByRef b => $"{CanonType(b.ElementType)}&",
                MTypePointer p => $"{CanonType(p.ElementType)}*",
                MTypeGenericTypePlaceHolder t => $"!{t.Index}",
                MTypeGenericMethodPlaceHolder m => $"!!{m.Index}",
                MTypeModified m =>
                    $"{CanonType(m.UnmodifiedType)} {(m.Required ? "modreq" : "modopt")}({CanonType(m.ModifierType)})",
                _ => throw new UnsupportedMetadataException($"Unexpected type in signature: {type}")
            };

            static string QualifiedName(string? ns, string name)
            {
                return string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";
            }
        }

        /// <summary>
        /// Resolves type references to their definitions in other assemblies, using the same resolver as IL
        /// verification. Follows type forwarders. Safe to use from multiple threads.
        /// </summary>
        private sealed class TypeDefResolver
        {
            private const int MaxForwardDepth = 8;

            private readonly IResolver _resolver;
            private readonly ConcurrentDictionary<string, MetadataReader?> _readers = new();
            private readonly ConcurrentDictionary<MetadataReader, Dictionary<(string, string), TypeDefinitionHandle>>
                _topLevelTypes = new();
            private readonly ConcurrentDictionary<MTypeReferenced, (MetadataReader, TypeDefinitionHandle)?> _cache =
                new();

            public TypeDefResolver(IResolver resolver)
            {
                _resolver = resolver;
            }

            public bool TryResolve(
                MTypeReferenced type,
                out MetadataReader reader,
                out TypeDefinitionHandle typeDef)
            {
                var result = _cache.GetOrAdd(type, ResolveCore);
                if (result is var (r, h))
                {
                    reader = r;
                    typeDef = h;
                    return true;
                }

                reader = default!;
                typeDef = default;
                return false;
            }

            private (MetadataReader, TypeDefinitionHandle)? ResolveCore(MTypeReferenced type)
            {
                switch (type.ResolutionScope)
                {
                    case MResScopeAssembly assembly:
                        return FindTopLevel(assembly.Name, type.Namespace ?? "", type.Name, 0);

                    case MResScopeType { Type: MTypeReferenced enclosing }:
                    {
                        if (!TryResolve(enclosing, out var reader, out var enclosingDef))
                            return null;

                        foreach (var nested in reader.GetTypeDefinition(enclosingDef)
                                     .GetNestedTypes()
                                     .Where(nested =>
                                         reader.StringComparer.Equals(reader.GetTypeDefinition(nested).Name,
                                             type.Name)))
                        {
                            return (reader, nested);
                        }

                        return null;
                    }

                    default:
                        return null;
                }
            }

            private (MetadataReader, TypeDefinitionHandle)? FindTopLevel(
                string assemblyName,
                string ns,
                string name,
                int depth)
            {
                if (depth > MaxForwardDepth)
                    return null;

                var reader = GetReader(assemblyName);
                if (reader == null)
                    return null;

                var types = _topLevelTypes.GetOrAdd(reader, IndexTopLevelTypes);
                if (types.TryGetValue((ns, name), out var handle))
                    return (reader, handle);

                // Type forwarders, e.g. System.Runtime -> System.Private.CoreLib.
                foreach (var exportedHandle in reader.ExportedTypes)
                {
                    var exported = reader.GetExportedType(exportedHandle);
                    if (exported.Implementation.Kind != HandleKind.AssemblyReference
                        || !reader.StringComparer.Equals(exported.Name, name)
                        || !reader.StringComparer.Equals(exported.Namespace, ns))
                    {
                        continue;
                    }

                    var target = reader.GetAssemblyReference((AssemblyReferenceHandle) exported.Implementation);
                    return FindTopLevel(reader.GetString(target.Name), ns, name, depth + 1);
                }

                return null;
            }

            private MetadataReader? GetReader(string assemblyName)
            {
                return _readers.GetOrAdd(assemblyName, n =>
                {
                    var peReader = _resolver.ResolveAssembly(new AssemblyNameInfo(n));
                    return peReader is { HasMetadata: true } ? peReader.GetMetadataReader() : null;
                });
            }

            private static Dictionary<(string, string), TypeDefinitionHandle> IndexTopLevelTypes(MetadataReader reader)
            {
                var dict = new Dictionary<(string, string), TypeDefinitionHandle>();
                foreach (var handle in reader.TypeDefinitions)
                {
                    var def = reader.GetTypeDefinition(handle);
                    if (def.IsNested)
                        continue;

                    dict.TryAdd((reader.GetString(def.Namespace), reader.GetString(def.Name)), handle);
                }

                return dict;
            }
        }
    }
}
