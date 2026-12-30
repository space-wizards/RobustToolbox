using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using ILVerify;

namespace Robust.Shared.ContentPack
{
    internal sealed partial class AssemblyTypeChecker
    {
        /// <summary>
        /// Find writes to readonly fields of other assemblies. We have to ignore ILVerify's InitOnly error for this.
        /// </summary>
        /// <remarks>
        /// Taking the address of a readonly struct field is still allowed, the C# compiler does that for method calls.
        /// </remarks>
        private static void CheckInitOnlyWrites(
            PEReader peReader,
            MetadataReader reader,
            List<(MemberReferenceHandle handle, MMemberRef parsed)> members,
            IResolver resolver,
            ConcurrentBag<SandboxError> errors)
        {
            var typeResolver = new TypeDefResolver(resolver);
            var initOnly = new Dictionary<EntityHandle, bool>();
            foreach (var (handle, member) in members)
            {
                if (member is MMemberRefField field && IsExternalInitOnly(typeResolver, field, out var isReferenceType))
                    initOnly.Add(handle, isReferenceType);
            }

            if (initOnly.Count == 0)
                return;

            foreach (var methodHandle in reader.MethodDefinitions)
            {
                var method = reader.GetMethodDefinition(methodHandle);
                if (method.RelativeVirtualAddress == 0)
                    continue;

                var ilReader = new ILReader(peReader.GetMethodBody(method.RelativeVirtualAddress).GetILBytes()!);
                while (ilReader.MoveNext(out var instruction))
                {
                    var isStore = instruction.OpCode is ILOpCode.Stfld or ILOpCode.Stsfld;
                    if (!isStore && instruction.OpCode is not (ILOpCode.Ldflda or ILOpCode.Ldsflda))
                        continue;

                    var token = MetadataTokens.EntityHandle((int) instruction.Argument);
                    if (initOnly.TryGetValue(token, out var isReferenceType) && (isStore || isReferenceType))
                    {
                        errors.Add(new SandboxError(
                            $"Writing to external readonly fields is not allowed: {DisplayHandle(reader, token)} in {FormatMethodName(reader, method)}"));
                    }
                }
            }
        }

        private static bool IsExternalInitOnly(
            TypeDefResolver resolver,
            MMemberRefField field,
            out bool isReferenceType)
        {
            isReferenceType = false;

            var parent = field.ParentType is MTypeGeneric generic ? generic.GenericType : field.ParentType;
            if (parent is not MTypeReferenced referenced || !resolver.TryResolve(referenced, out var reader, out var typeDef))
                return false;

            foreach (var handle in reader.GetTypeDefinition(typeDef).GetFields())
            {
                var fieldDef = reader.GetFieldDefinition(handle);
                if (!reader.StringComparer.Equals(fieldDef.Name, field.Name))
                    continue;

                isReferenceType = IsReferenceTypeField(reader, fieldDef);
                return (fieldDef.Attributes & FieldAttributes.InitOnly) != 0;
            }

            return false;
        }

        private static bool IsReferenceTypeField(MetadataReader reader, FieldDefinition field)
        {
            var blob = reader.GetBlobReader(field.Signature);
            blob.ReadSignatureHeader();

            var code = blob.ReadCompressedInteger();
            while (code is (int) SignatureTypeCode.RequiredModifier or (int) SignatureTypeCode.OptionalModifier)
            {
                blob.ReadTypeHandle();
                code = blob.ReadCompressedInteger();
            }

            if (code == (int) SignatureTypeCode.GenericTypeInstance)
                code = blob.ReadCompressedInteger();

            return code is (int) SignatureTypeKind.Class
                or (int) SignatureTypeCode.String
                or (int) SignatureTypeCode.Object
                or (int) SignatureTypeCode.Array
                or (int) SignatureTypeCode.SZArray;
        }
    }
}
