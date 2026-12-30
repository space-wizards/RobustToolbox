using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using Pidgin;
using Robust.Shared.Log;

namespace Robust.Shared.ContentPack;

internal sealed partial class AssemblyTypeChecker
{
    /// <summary>
    /// Checks member references against the <see cref="SandboxConfig.BlockedMembers"/> deny list.
    /// </summary>
    /// <remarks>
    /// This is a separate pass from <see cref="CheckMemberReferences"/> on purpose, the whitelist pass
    /// short-circuits on whitelisted namespaces (e.g. all of <c>Robust.*</c>), so it can never deny a member there.
    /// </remarks>
    private static void CheckBlockedMembers(
        SandboxConfig sandboxConfig,
        List<(MemberReferenceHandle handle, MMemberRef parsed)> members,
        ConcurrentBag<SandboxError> errors,
        ConcurrentBag<EntityHandle> badReferences)
    {
        if (sandboxConfig.BlockedMembers.Count == 0)
            return;

        foreach (var (handle, memberRef) in members)
        {
            var parentType = memberRef.ParentType;
            if (parentType is MTypeGeneric generic)
                parentType = generic.GenericType;

            if (parentType is not MTypeReferenced { Namespace: { } ns } referenced)
                continue;

            if (!sandboxConfig.BlockedMembers.TryGetValue(ns, out var nsTypes) ||
                !nsTypes.TryGetValue(referenced.Name, out var typeCfg))
            {
                continue;
            }

            if (!IsMemberBlocked(typeCfg, memberRef))
                continue;

            errors.Add(new SandboxError($"Access to member not allowed: {memberRef}"));
            badReferences.Add(handle);
        }
    }

    private static bool IsMemberBlocked(TypeConfig typeCfg, MMemberRef memberRef)
    {
        if (typeCfg.All)
            return true;

        switch (memberRef)
        {
            case MMemberRefField field:
                foreach (var blocked in typeCfg.FieldsParsed)
                {
                    if (blocked.Name == field.Name && field.FieldType.WhitelistEquals(blocked.FieldType))
                        return true;
                }

                return false;

            case MMemberRefMethod method:
                foreach (var blocked in typeCfg.MethodsParsed)
                {
                    if (blocked.Name != method.Name ||
                        blocked.GenericParameterCount != method.GenericParameterCount ||
                        blocked.ParameterTypes.Length != method.ParameterTypes.Length ||
                        !method.ReturnType.WhitelistEquals(blocked.ReturnType))
                    {
                        continue;
                    }

                    var paramsMatch = true;
                    for (var i = 0; i < method.ParameterTypes.Length; i++)
                    {
                        if (!method.ParameterTypes[i].WhitelistEquals(blocked.ParameterTypes[i]))
                        {
                            paramsMatch = false;
                            break;
                        }
                    }

                    if (paramsMatch)
                        return true;
                }

                return false;

            default:
                throw new ArgumentOutOfRangeException(nameof(memberRef));
        }
    }

    /// <summary>
    /// Returns a description of every <see cref="SandboxConfig.BlockedMembers"/> entry that does not
    /// correspond to a real type or member
    /// </summary>
    internal static List<string> FindUnresolvedBlockedMembers(ISawmill sawmill)
    {
        var cfg = LoadConfig(sawmill);
        var unresolved = new List<string>();
        var assemblies = AppDomain.CurrentDomain.GetAssemblies();

        foreach (var (ns, types) in cfg.BlockedMembers)
        {
            foreach (var (typeName, typeCfg) in types)
            {
                var fullName = $"{ns}.{typeName}";
                var type = assemblies
                    .Select(a => a.GetType(fullName, throwOnError: false))
                    .FirstOrDefault(t => t != null);

                if (type == null)
                {
                    unresolved.Add($"Type not found: {fullName}");
                    continue;
                }

                if (typeCfg.NestedTypes is { Count: > 0 })
                    unresolved.Add($"{fullName}: NestedTypes are not supported in BlockedMembers");

                if (typeCfg.All)
                    continue;

                foreach (var m in typeCfg.Methods ?? Array.Empty<string>())
                {
                    if (!MethodParser.Parse(m).Success)
                        unresolved.Add($"{fullName}: unparseable method '{m}'");
                }

                foreach (var f in typeCfg.Fields ?? Array.Empty<string>())
                {
                    if (!FieldParser.Parse(f).Success)
                        unresolved.Add($"{fullName}: unparseable field '{f}'");
                }

                const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                                           BindingFlags.Static | BindingFlags.DeclaredOnly;

                var methods = type.GetMethods(flags)
                    .Cast<MethodBase>()
                    .Concat(type.GetConstructors(flags))
                    .ToArray();

                foreach (var blocked in typeCfg.MethodsParsed)
                {
                    if (!methods.Any(m => ReflectionMethodMatches(m, blocked)))
                        unresolved.Add($"{fullName}: no method matches '{FormatDefine(blocked)}'");
                }

                var fields = type.GetFields(flags);
                foreach (var blocked in typeCfg.FieldsParsed)
                {
                    if (!fields.Any(f => f.Name == blocked.Name && ReflectionTypeMatches(f.FieldType, blocked.FieldType)))
                        unresolved.Add($"{fullName}: no field matches '{blocked.FieldType} {blocked.Name}'");
                }
            }
        }

        return unresolved;
    }

    private static string FormatDefine(WhitelistMethodDefine define)
    {
        var generic = define.GenericParameterCount > 0
            ? $"<{new string(',', define.GenericParameterCount - 1)}>"
            : "";

        return $"{define.ReturnType} {define.Name}{generic}({string.Join(", ", define.ParameterTypes)})";
    }

    private static bool ReflectionMethodMatches(MethodBase method, WhitelistMethodDefine define)
    {
        if (method.Name != define.Name)
            return false;

        var genericCount = method.IsGenericMethodDefinition ? method.GetGenericArguments().Length : 0;
        if (genericCount != define.GenericParameterCount)
            return false;

        var returnType = method is MethodInfo info ? info.ReturnType : typeof(void);
        if (!ReflectionTypeMatches(returnType, define.ReturnType))
            return false;

        var parameters = method.GetParameters();
        if (parameters.Length != define.ParameterTypes.Length)
            return false;

        for (var i = 0; i < parameters.Length; i++)
        {
            if (!ReflectionTypeMatches(parameters[i].ParameterType, define.ParameterTypes[i]))
                return false;
        }

        return true;
    }

    private static bool ReflectionTypeMatches(Type type, MType mType)
    {
        switch (mType)
        {
            case MTypePrimitive primitive:
                return PrimitiveToClrType(primitive.TypeCode) == type;

            case MTypeParsed parsed:
                if (parsed.NestedParent != null)
                {
                    return type.IsNested && type.Name == parsed.FullName &&
                           ReflectionTypeMatches(type.DeclaringType!, parsed.NestedParent);
                }

                return !type.IsNested && type.FullName == parsed.FullName;

            case MTypeGeneric generic:
            {
                if (!type.IsConstructedGenericType)
                    return false;

                var args = type.GetGenericArguments();
                if (args.Length != generic.TypeArguments.Length)
                    return false;

                if (!ReflectionTypeMatches(type.GetGenericTypeDefinition(), generic.GenericType))
                    return false;

                for (var i = 0; i < args.Length; i++)
                {
                    if (!ReflectionTypeMatches(args[i], generic.TypeArguments[i]))
                        return false;
                }

                return true;
            }

            case MTypeSZArray array:
                return type.IsSZArray && ReflectionTypeMatches(type.GetElementType()!, array.ElementType);

            case MTypeByRef byRef:
                return type.IsByRef && ReflectionTypeMatches(type.GetElementType()!, byRef.ElementType);

            case MTypeGenericTypePlaceHolder typePlaceHolder:
                return type.IsGenericTypeParameter && type.GenericParameterPosition == typePlaceHolder.Index;

            case MTypeGenericMethodPlaceHolder methodPlaceHolder:
                return type.IsGenericMethodParameter && type.GenericParameterPosition == methodPlaceHolder.Index;

            default:
                return false;
        }
    }

    private static Type? PrimitiveToClrType(PrimitiveTypeCode code)
    {
        return code switch
        {
            PrimitiveTypeCode.Void => typeof(void),
            PrimitiveTypeCode.Boolean => typeof(bool),
            PrimitiveTypeCode.Char => typeof(char),
            PrimitiveTypeCode.SByte => typeof(sbyte),
            PrimitiveTypeCode.Byte => typeof(byte),
            PrimitiveTypeCode.Int16 => typeof(short),
            PrimitiveTypeCode.UInt16 => typeof(ushort),
            PrimitiveTypeCode.Int32 => typeof(int),
            PrimitiveTypeCode.UInt32 => typeof(uint),
            PrimitiveTypeCode.Int64 => typeof(long),
            PrimitiveTypeCode.UInt64 => typeof(ulong),
            PrimitiveTypeCode.Single => typeof(float),
            PrimitiveTypeCode.Double => typeof(double),
            PrimitiveTypeCode.String => typeof(string),
            PrimitiveTypeCode.TypedReference => typeof(TypedReference),
            PrimitiveTypeCode.IntPtr => typeof(nint),
            PrimitiveTypeCode.UIntPtr => typeof(nuint),
            PrimitiveTypeCode.Object => typeof(object),
            _ => null
        };
    }
}
