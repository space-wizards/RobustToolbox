using System;
using System.Collections;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Robust.Shared.Collections;

namespace Robust.Shared.Serialization;

/// <summary>
/// Rejects serialized network payloads for this type above the specified byte size.
/// </summary>
/// <remarks>
/// For a type sent inside a <see cref="NetValidateAttribute"/> member the size includes the outer object.
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = true)]
public sealed class NetMaxSizeAttribute(int bytes) : Attribute
{
    public int Bytes { get; } = bytes;
}

/// <summary>
/// Rejects deserialized network field or property values above the specified length.
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = true)]
public sealed class NetMaxLengthAttribute(int length) : Attribute
{
    public int Length { get; } = length;
}

/// <summary>
/// Also applies the limits of the value stored in this field or property when validating its owner.
/// Without this only the outermost network object is validated.
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = true)]
public sealed class NetValidateAttribute : Attribute;

public interface INetValidationManager
{
    void RegisterTypes(IEnumerable<Type> types);
    void RegisterType<T>();
    void RegisterType(Type type);
    void ValidateSerializedSize<T>(int bytes);
    void ValidateSerializedSize(Type type, int bytes);
    void ValidateObject<T>(T? value);

    /// <summary>
    /// Validates the lengths of a value along with the size it serialized to, including any nested values.
    /// </summary>
    void ValidateObject<T>(T? value, int bytes);
}

public sealed class NetValidationManager : INetValidationManager
{
    private sealed record LengthMember(MemberInfo Member, int MaxLength, PropertyInfo? Count);

    private sealed record ValidationData(LengthMember[] LengthMembers, MemberInfo[] NestedMembers, int? SerializedSizeLimit);

    private FrozenDictionary<Type, ValidationData> _registeredTypes =
        new Dictionary<Type, ValidationData>().ToFrozenDictionary();

    public void RegisterTypes(IEnumerable<Type> types)
    {
        var registeredTypes = new Dictionary<Type, ValidationData>(_registeredTypes);

        foreach (var type in types)
        {
            registeredTypes.TryAdd(type, BuildValidationData(type));
        }

        _registeredTypes = registeredTypes.ToFrozenDictionary();
    }

    public void RegisterType<T>()
    {
        RegisterType(typeof(T));
    }

    public void RegisterType(Type type)
    {
        if (_registeredTypes.ContainsKey(type))
            return;

        var registeredTypes = new Dictionary<Type, ValidationData>(_registeredTypes)
        {
            [type] = BuildValidationData(type)
        };

        _registeredTypes = registeredTypes.ToFrozenDictionary();
    }

    public void ValidateSerializedSize<T>(int bytes)
    {
        ValidateSerializedSize(typeof(T), bytes);
    }

    public void ValidateSerializedSize(Type type, int bytes)
    {
        if (!_registeredTypes.TryGetValue(type, out var data) || data.SerializedSizeLimit is not { } max)
            return;

        if (bytes > max)
            throw new InvalidDataException($"{type.Name} serialized size {bytes} exceeds maximum {max}.");
    }

    public void ValidateObject<T>(T? value)
    {
        ValidateObject(value, null);
    }

    public void ValidateObject<T>(T? value, int bytes)
    {
        ValidateObject(value, (int?) bytes);
    }

    private void ValidateObject(object? value, int? bytes)
    {
        if (value == null)
            return;

        var type = value.GetType();
        if (!_registeredTypes.TryGetValue(type, out var data))
            return;

        if (bytes > data.SerializedSizeLimit)
            throw new InvalidDataException($"{type.Name} serialized size {bytes} exceeds maximum {data.SerializedSizeLimit}.");

        foreach (var member in data.LengthMembers)
        {
            ValidateLength(type, member, GetMemberValue(member.Member, value));
        }

        foreach (var member in data.NestedMembers)
        {
            ValidateObject(GetMemberValue(member, value), bytes);
        }
    }

    private static ValidationData BuildValidationData(Type type)
        => new(
            BuildLengthMembers(type),
            BuildNestedMembers(type),
            type.GetCustomAttribute<NetMaxSizeAttribute>(true)?.Bytes);

    private static LengthMember[] BuildLengthMembers(Type type)
    {
        var members = new ValueList<LengthMember>();

        foreach (var field in GetFields(type))
        {
            var attr = field.GetCustomAttribute<NetMaxLengthAttribute>(true);
            if (attr == null)
                continue;

            members.Add(new LengthMember(field, attr.Length, GetCountProperty(type, field, field.FieldType)));
        }

        foreach (var property in GetProperties(type))
        {
            var attr = property.GetCustomAttribute<NetMaxLengthAttribute>(true);
            if (attr == null || property.GetIndexParameters().Length != 0)
                continue;

            members.Add(new LengthMember(property, attr.Length, GetCountProperty(type, property, property.PropertyType)));
        }

        return members.ToArray();
    }

    private static MemberInfo[] BuildNestedMembers(Type type)
    {
        var members = new ValueList<MemberInfo>();

        foreach (var field in GetFields(type))
        {
            if (field.IsDefined(typeof(NetValidateAttribute), true))
                members.Add(field);
        }

        foreach (var property in GetProperties(type))
        {
            if (property.IsDefined(typeof(NetValidateAttribute), true) && property.GetIndexParameters().Length == 0)
                members.Add(property);
        }

        return members.ToArray();
    }

    private static object? GetMemberValue(MemberInfo member, object value)
    {
        return member switch
        {
            FieldInfo field => field.GetValue(value),
            PropertyInfo property => property.GetValue(value),
            _ => throw new ArgumentOutOfRangeException(nameof(member))
        };
    }

    private static IEnumerable<FieldInfo> GetFields(Type type)
    {
        for (var current = type; current != null; current = current.BaseType)
        {
            foreach (var field in current.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                yield return field;
            }
        }
    }

    private static IEnumerable<PropertyInfo> GetProperties(Type type)
    {
        for (var current = type; current != null; current = current.BaseType)
        {
            foreach (var property in current.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                yield return property;
            }
        }
    }

    /// <summary>
    /// Gets the count for types such as <see cref="HashSet{T}"/> that only implement the generic collection interfaces.
    /// </summary>
    /// <remarks>
    /// Throws for types without a length so that it gets noticed on startup and not when it disconnects someone.
    /// </remarks>
    private static PropertyInfo? GetCountProperty(Type owner, MemberInfo member, Type type)
    {
        if (type == typeof(string) || typeof(ICollection).IsAssignableFrom(type))
            return null;

        foreach (var iface in type.GetInterfaces().Append(type))
        {
            if (!iface.IsInterface || !iface.IsGenericType)
                continue;

            var definition = iface.GetGenericTypeDefinition();
            if (definition == typeof(ICollection<>) || definition == typeof(IReadOnlyCollection<>))
                return iface.GetProperty(nameof(ICollection.Count));
        }

        throw new InvalidOperationException($"{owner}.{member.Name} has {nameof(NetMaxLengthAttribute)} but {type} has no length.");
    }

    private static void ValidateLength(Type owner, LengthMember member, object? value)
    {
        var length = GetLength(value, member.Count);

        if (length > member.MaxLength)
            throw new InvalidDataException($"{owner.Name}.{member.Member.Name} length {length} exceeds maximum {member.MaxLength}.");
    }

    private static int? GetLength(object? value, PropertyInfo? count)
    {
        return value switch
        {
            null => null,
            string str => str.Length,
            Array array => array.Length,
            ICollection collection => collection.Count,
            _ => (int?) count!.GetValue(value)
        };
    }
}
