using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Metadata;

namespace Robust.Shared.ContentPack;

internal sealed partial class AssemblyTypeChecker
{
    private const string NotContentImplementableNamespace = "Robust.Shared.Analyzers";
    private const string NotContentImplementableName = "NotContentImplementableAttribute";
    private static readonly string NotContentImplementableAssemblyName =
        typeof(NotContentImplementableAttribute).Assembly.GetName().Name!;

    /// <summary>
    /// Checks the interfaces explicitly declared by each type in an assembly for an enforced <see cref="NotContentImplementableAttribute"/>  attribute.
    /// </summary>
    private void CheckNotContentImplementable(
        MetadataReader reader,
        Resolver resolver,
        ConcurrentBag<SandboxError> errors)
    {
        foreach (var typeHandle in reader.TypeDefinitions)
        {
            var type = GetTypeFromDefinition(reader, typeHandle);
            var typeDefinition = reader.GetTypeDefinition(typeHandle);
            foreach (var implementationHandle in typeDefinition.GetInterfaceImplementations())
            {
                var implementation = reader.GetInterfaceImplementation(implementationHandle);
                ResolvedMetadataType interfaceType;
                try
                {
                    interfaceType = ResolveMetadataType(reader, implementation.Interface, resolver);
                }
                catch (UnsupportedMetadataException e)
                {
                    // an interface that isn't resolvable can't be trusted.
                    errors.Add(new SandboxError(
                        $"Unable to check interface implementation by {type} for [NotContentImplementable]: {e.Message}"));
                    continue;
                }

                var visited = new HashSet<string>();
                if (TryFindNotContentImplementableInterface(interfaceType, resolver, visited, errors, out var marked))
                {
                    var markedType = GetTypeFromDefinition(marked.Reader, marked.Handle);
                    errors.Add(new SandboxError(
                        $"Content type {type} implements interface {markedType} marked [NotContentImplementable]"));
                }
            }
        }
    }

    private static bool TryFindNotContentImplementableInterface(
        ResolvedMetadataType type,
        Resolver resolver,
        HashSet<string> visited,
        ConcurrentBag<SandboxError> errors,
        out ResolvedMetadataType marked)
    {
        var typeDefinition = type.Reader.GetTypeDefinition(type.Handle);
        var typeName = GetTypeFromDefinition(type.Reader, type.Handle).ToString();
        var assemblyName = type.Reader.GetString(type.Reader.GetAssemblyDefinition().Name);
        // untrusted metadata can repeat interface references or form cycles.
        // as such to prevent infinite recursion we are noting it down.
        if (!visited.Add($"{assemblyName}:{typeName}"))
        {
            marked = default;
            return false;
        }

        if ((typeDefinition.Attributes & TypeAttributes.Interface) != 0)
        {
            try
            {
                if (HasEnforcedNotContentImplementableAttribute(type.Reader, typeDefinition))
                {
                    marked = type;
                    return true;
                }
            }
            catch (Exception e) when (e is UnsupportedMetadataException or BadImageFormatException or ArgumentException or EndOfStreamException)
            {
                // if marker metadata is malformed, treating it as hint could bypass the restriction.
                errors.Add(new SandboxError(
                    $"Unable to check [NotContentImplementable] on {typeName}: {e.Message}"));
                marked = type; // doesn't matter, but eh.
                return true;
            }
        }

        // an interface can inherit from several other interfaces. We go through every parent
        // even when this interface has isn't enforced, since an ancestor may be.
        foreach (var implementationHandle in typeDefinition.GetInterfaceImplementations())
        {
            var implementation = type.Reader.GetInterfaceImplementation(implementationHandle);
            ResolvedMetadataType inheritedInterface;
            try
            {
                inheritedInterface = ResolveMetadataType(type.Reader, implementation.Interface, resolver);
            }
            catch (UnsupportedMetadataException e)
            {
                // a parent that isn't real is also a violation. otherwise you'd be able to hide it up the chain.
                errors.Add(new SandboxError(
                    $"Unable to check inherited interface on {typeName} for [NotContentImplementable]: {e.Message}"));
                continue;
            }

            if (TryFindNotContentImplementableInterface(inheritedInterface, resolver, visited, errors, out marked))
            {
                return true;
            }
        }

        marked = default;
        return false;
    }

    private static bool HasEnforcedNotContentImplementableAttribute(MetadataReader reader, TypeDefinition type)
    {
        // attribute constructor metadata is represented differently depending on whether its
        // declaring type is defined in this assembly or referenced from another assembly.
        // though i cant actually think of a case where it would be in a Robust.* assembly.
        foreach (var attributeHandle in type.GetCustomAttributes())
        {
            var attribute = reader.GetCustomAttribute(attributeHandle);
            EntityHandle attributeType;
            switch (attribute.Constructor.Kind)
            {
                case HandleKind.MethodDefinition:
                    attributeType = reader.GetMethodDefinition((MethodDefinitionHandle) attribute.Constructor)
                        .GetDeclaringType();
                    // for a locally defined constructor, also require the engine assembly.
                    if (reader.GetString(reader.GetAssemblyDefinition().Name) != NotContentImplementableAssemblyName)
                    {
                        continue;
                    }

                    if (IsNotContentImplementableType(reader, attributeType))
                    {
                        return IsEnforcedNotContentImplementableAttribute(reader, attribute);
                    }

                    break;

                case HandleKind.MemberReference:
                    attributeType = reader.GetMemberReference((MemberReferenceHandle) attribute.Constructor).Parent;
                    // for a referenced constructor, verify both the attribute's namespace/name
                    // and the assembly reference before interpreting its serialized arguments.
                    if (IsNotContentImplementableTypeReference(reader, attributeType))
                    {
                        return IsEnforcedNotContentImplementableAttribute(reader, attribute);
                    }

                    break;
            }
        }

        return false;
    }

    /// <summary>
    /// Checks if the <see cref="NotContentImplementableAttribute"/> is set to be enforced.
    /// </summary>
    private static bool IsEnforcedNotContentImplementableAttribute(MetadataReader reader, CustomAttribute attribute)
    {
        // we aren't instantiating the attribute to read the enforce property.
        // after all, we are in a sandbox boundary right now.
        // as such: manual decoding of parameters.
        var signature = attribute.Constructor.Kind switch
        {
            HandleKind.MethodDefinition => reader.GetMethodDefinition((MethodDefinitionHandle) attribute.Constructor)
                .DecodeSignature(new TypeProvider(), 0),
            HandleKind.MemberReference => reader.GetMemberReference((MemberReferenceHandle) attribute.Constructor)
                .DecodeMethodSignature(new TypeProvider(), 0),
            _ => throw new UnsupportedMetadataException(
                $"Unsupported [NotContentImplementable] constructor handle: {attribute.Constructor.Kind}")
        };

        // checking for both parameterless and the single-bool, everything else is rejected
        if (signature.ParameterTypes.Length > 1 ||
            signature.ParameterTypes.Length == 1 &&
            signature.ParameterTypes[0] is not MTypePrimitive { TypeCode: PrimitiveTypeCode.Boolean })
        {
            throw new UnsupportedMetadataException("Unsupported [NotContentImplementable] constructor signature");
        }

        var blob = reader.GetBlobReader(attribute.Value);
        if (blob.ReadUInt16() != 1)
        {
            throw new UnsupportedMetadataException("Invalid [NotContentImplementable] attribute");
        }

        // No constructor argument means its enforced
        var enforce = true;
        if (signature.ParameterTypes.Length == 1)
        {
            var enforceValue = blob.ReadByte();
            if (enforceValue > 1)
            {
                throw new UnsupportedMetadataException("Invalid [NotContentImplementable] enforce value");
            }

            enforce = enforceValue != 0;
        }

        if (blob.ReadUInt16() != 0 || blob.RemainingBytes != 0)
        {
            throw new UnsupportedMetadataException("Unsupported [NotContentImplementable] named arguments");
        }

        return enforce;
    }

    private static bool IsNotContentImplementableType(MetadataReader reader, EntityHandle handle)
    {
        if (handle.Kind != HandleKind.TypeDefinition)
        {
            return false;
        }

        var type = reader.GetTypeDefinition((TypeDefinitionHandle) handle);
        return type.GetDeclaringType().IsNil &&
               reader.GetString(type.Namespace) == NotContentImplementableNamespace &&
               reader.GetString(type.Name) == NotContentImplementableName;
    }

    private static bool IsNotContentImplementableTypeReference(MetadataReader reader, EntityHandle handle)
    {
        // explicitly checking here if it is a reference to the engine attribute.
        if (handle.Kind != HandleKind.TypeReference)
        {
            return false;
        }

        var type = reader.GetTypeReference((TypeReferenceHandle) handle);
        if (type.ResolutionScope.Kind != HandleKind.AssemblyReference ||
            reader.GetString(type.Namespace) != NotContentImplementableNamespace ||
            reader.GetString(type.Name) != NotContentImplementableName)
        {
            return false;
        }

        var assembly = reader.GetAssemblyReference((AssemblyReferenceHandle) type.ResolutionScope);
        return reader.GetString(assembly.Name) == NotContentImplementableAssemblyName;
    }

    private static ResolvedMetadataType ResolveMetadataType(MetadataReader reader, EntityHandle handle, Resolver resolver)
    {
        // declarations can be encoded directly as a reference to another assembly
        // or as a TypeSpecification (like a constructed generic interface)
        switch (handle.Kind)
        {
            case HandleKind.TypeDefinition:
                return new ResolvedMetadataType(reader, (TypeDefinitionHandle) handle);

            case HandleKind.TypeReference:
                return ResolveMetadataType(reader, ParseTypeReference(reader, (TypeReferenceHandle) handle), resolver);

            case HandleKind.TypeSpecification:
            {
                var type = reader.GetTypeSpecification((TypeSpecificationHandle) handle)
                    .DecodeSignature(new TypeProvider(), 0);
                return ResolveMetadataType(reader, type, resolver);
            }

            default:
                throw new UnsupportedMetadataException($"Unsupported interface type handle: {handle.Kind}");
        }
    }

    private static ResolvedMetadataType ResolveMetadataType(MetadataReader reader, MType type, Resolver resolver)
    {
        switch (type)
        {
            case MTypeGeneric generic:
                // The attribute is attached to the generic interface definition and not to any of its type arguments
                // so we inspect the generic definition itself.
                return ResolveMetadataType(reader, generic.GenericType, resolver);

            case MTypeDefined defined:
                return ResolveDefinedType(reader, defined);

            case MTypeReferenced referenced:
                return ResolveReferencedType(reader, referenced, resolver);

            default:
                throw new UnsupportedMetadataException($"Unsupported interface signature type: {type}");
        }
    }

    private static ResolvedMetadataType ResolveDefinedType(MetadataReader reader, MTypeDefined type)
    {
        if (type.Enclosing != null)
        {
            var parent = ResolveDefinedType(reader, type.Enclosing);
            return FindNestedType(parent, type.Name);
        }

        var handle = FindTopLevelType(reader, type.Name, type.Namespace);
        if (handle.IsNil)
        {
            throw new UnsupportedMetadataException($"Unable to resolve interface type {type}");
        }

        return new ResolvedMetadataType(reader, handle);
    }

    private static ResolvedMetadataType ResolveReferencedType(
        MetadataReader reader,
        MTypeReferenced type,
        Resolver resolver)
    {
        if (type.ResolutionScope is MResScopeType parentScope)
        {
            var parent = ResolveMetadataType(reader, parentScope.Type, resolver);
            return FindNestedType(parent, type.Name);
        }

        if (type.ResolutionScope is not MResScopeAssembly assemblyScope)
        {
            throw new UnsupportedMetadataException($"Unsupported interface resolution scope: {type.ResolutionScope}");
        }

        var peReader = resolver.ResolveAssembly(new AssemblyNameInfo(assemblyScope.Name));
        if (peReader == null)
        {
            throw new UnsupportedMetadataException($"Unable to resolve assembly {assemblyScope.Name} for interface {type}");
        }

        return FindTopLevelTypeOrForwarder(
            peReader.GetMetadataReader(),
            type.Name,
            type.Namespace,
            resolver,
            new HashSet<string>());
    }

    private static ResolvedMetadataType FindTopLevelTypeOrForwarder(
        MetadataReader reader,
        string name,
        string? @namespace,
        Resolver resolver,
        HashSet<string> visited)
    {
        var handle = FindTopLevelType(reader, name, @namespace);
        if (!handle.IsNil)
        {
            return new ResolvedMetadataType(reader, handle);
        }

        var assemblyName = reader.GetString(reader.GetAssemblyDefinition().Name);
        var forwardKey = $"{assemblyName}:{@namespace}.{name}";
        // forwarding assemblies could proof silly, so we also keep track of recursion here
        if (!visited.Add(forwardKey))
        {
            throw new UnsupportedMetadataException($"Circular type forwarder for {@namespace}.{name}");
        }

        foreach (var exportedTypeHandle in reader.ExportedTypes)
        {
            var exportedType = reader.GetExportedType(exportedTypeHandle);
            if (!exportedType.IsForwarder ||
                reader.GetString(exportedType.Name) != name ||
                (exportedType.Namespace.IsNil ? null : reader.GetString(exportedType.Namespace)) != @namespace ||
                exportedType.Implementation.Kind != HandleKind.AssemblyReference)
            {
                continue;
            }

            var forwardAssembly = reader.GetAssemblyReference((AssemblyReferenceHandle) exportedType.Implementation);
            var forwardAssemblyName = reader.GetString(forwardAssembly.Name);
            var forwardReader = resolver.ResolveAssembly(new AssemblyNameInfo(forwardAssemblyName));
            if (forwardReader == null)
            {
                throw new UnsupportedMetadataException(
                    $"Unable to resolve forwarded assembly {forwardAssemblyName} for interface {@namespace}.{name}");
            }

            return FindTopLevelTypeOrForwarder(
                forwardReader.GetMetadataReader(),
                name,
                @namespace,
                resolver,
                visited);
        }

        throw new UnsupportedMetadataException($"Unable to resolve interface type {@namespace}.{name}");
    }

    private static TypeDefinitionHandle FindTopLevelType(MetadataReader reader, string name, string? @namespace)
    {
        foreach (var handle in reader.TypeDefinitions)
        {
            var type = reader.GetTypeDefinition(handle);
            if (type.GetDeclaringType().IsNil &&
                reader.GetString(type.Name) == name &&
                (type.Namespace.IsNil ? null : reader.GetString(type.Namespace)) == @namespace)
            {
                return handle;
            }
        }

        return default;
    }

    private static ResolvedMetadataType FindNestedType(ResolvedMetadataType parent, string name)
    {
        // the metadata name is unique among a type's immediate nested types, and the parent's
        // reader must be retained because the returned handle belongs to that same metadata file.
        foreach (var handle in parent.Reader.GetTypeDefinition(parent.Handle).GetNestedTypes())
        {
            if (parent.Reader.GetString(parent.Reader.GetTypeDefinition(handle).Name) == name)
            {
                return parent with { Handle = handle };
            }
        }

        throw new UnsupportedMetadataException($"Unable to resolve nested interface type {name}");
    }

    private readonly record struct ResolvedMetadataType(MetadataReader Reader, TypeDefinitionHandle Handle);
}
