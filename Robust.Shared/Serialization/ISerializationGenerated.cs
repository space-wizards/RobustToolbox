using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Robust.Shared.GameObjects;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Manager.Definition;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Validation;

#pragma warning disable CS0612 // Type or member is obsolete

namespace Robust.Shared.Serialization;

[NotContentImplementable(false)]
public interface ISerializationGenerated<T> : ISerializationGenerated
{
    /// <seealso cref="ISerializationManager.CreateCopy"/>
    [Obsolete("Use ISerializationManager.CreateCopy instead")]
    T Instantiate();

    /// <seealso cref="ISerializationManager.CreateCopy"/>
    [Obsolete("Use ISerializationManager.CreateCopy instead")]
    static virtual T StaticInstantiate()
    {
        throw new NotImplementedException();
    }

    /// <seealso cref="ISerializationManager.CreateCopy"/>
    [Obsolete("Use ISerializationManager.CreateCopy instead")]
    static virtual object StaticInstantiateObject()
    {
        throw new NotImplementedException();
    }

    /// <seealso cref="ISerializationManager.CopyTo"/>
    [Obsolete("Use ISerializationManager.CopyTo instead")]
    void Copy(
        ref T target,
        ISerializationManager serialization,
        SerializationHookContext hookCtx,
        ISerializationContext? context = null);

    /// <seealso cref="ISerializationManager.CopyTo"/>
    [Obsolete("Use ISerializationManager.CopyTo instead")]
    static virtual void CopyObj(
        T source,
        ref T target,
        ISerializationManager serialization,
        SerializationHookContext hookCtx,
        ISerializationContext? context)
    {
        throw new NotImplementedException();
    }

    /// <seealso cref="ISerializationManager.Read"/>
    [Obsolete("Use ISerializationManager.Read instead")]
    static virtual void Read(
        ref T target,
        MappingDataNode mappingDataNode,
        ISerializationManager serialization,
        SerializationHookContext hookCtx,
        ISerializationContext? context)
    {
        throw new NotImplementedException();
    }

    /// <seealso cref="ISerializationManager.Read"/>
    [Obsolete("Use ISerializationManager.Read instead")]
    static virtual void ReadObj(
        ref object target,
        MappingDataNode mappingDataNode,
        ISerializationManager serialization,
        SerializationHookContext hookCtx,
        ISerializationContext? context
    )
    {
        throw new NotImplementedException();
    }

    /// <seealso cref="ISerializationManager.Read"/>
    [Obsolete("Use ISerializationManager.Read instead")]
    void ReadComp(
        ref Component target,
        MappingDataNode mappingDataNode,
        ISerializationManager serialization,
        SerializationHookContext hookCtx,
        ISerializationContext? context)
    {
        throw new NotImplementedException();
    }

    /// <seealso cref="ISerializationManager.Write"/>
    [Obsolete("Use ISerializationManager.Write instead")]
    static virtual void Write(
        T obj,
        MappingDataNode mapping,
        ISerializationManager serialization,
        ISerializationContext? context,
        bool alwaysWrite,
        ImmutableArray<DataFieldDefinition> defaultValues)
    {
        throw new NotImplementedException();
    }

    [Obsolete("Used only in serialization source generation internally")]
    static virtual bool AreEqual(
        T left,
        T right,
        ISerializationManager serialization,
        ISerializationContext? context = null)
    {
        throw new NotImplementedException();
    }

    /// <seealso cref="ISerializationManager.ValidateNode"/>
    [Obsolete("Use ISerializationManager.ValidateNode instead")]
    static virtual void Validate(
        Dictionary<string, ValidationNode> nodes,
        MappingDataNode node,
        ISerializationManager serialization,
        ISerializationContext? context = null)
    {
        throw new NotImplementedException();
    }

    [Obsolete("Used only in serialization source generation internally")]
    static virtual ImmutableArray<DataFieldDefinition> GetFieldDefinitions(T? instance)
    {
        throw new NotImplementedException();
    }

    [Obsolete("Used only in serialization source generation internally")]
    static virtual DataFieldDefinition GetFieldDefinition(T? instance, int field)
    {
        throw new NotImplementedException();
    }

    [Obsolete("Used only in serialization source generation internally")]
    static virtual string[] GetDuplicates()
    {
        throw new NotImplementedException();
    }
}

[NotContentImplementable(false)]
public interface ISerializationGenerated
{
    /// <seealso cref="ISerializationManager.CopyTo"/>
    [Obsolete("Use ISerializationManager.CopyTo instead")]
    void Copy(
        ref object target,
        ISerializationManager serialization,
        SerializationHookContext hookCtx,
        ISerializationContext? context = null);
}

[Obsolete("Used only in serialization source generation internally")]
public enum ISerializationGeneratedRead
{
    Default = 0
}

[Obsolete("Used only in serialization source generation internally")]
public enum ISerializationGeneratedCopy
{
    Default = 0
}
