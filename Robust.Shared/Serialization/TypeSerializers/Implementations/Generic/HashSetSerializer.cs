using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using Robust.Shared.IoC;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Manager.Attributes;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Validation;
using Robust.Shared.Serialization.TypeSerializers.Interfaces;

namespace Robust.Shared.Serialization.TypeSerializers.Implementations.Generic
{
    [TypeSerializer]
    public sealed class HashSetSerializer<T> :
        BaseTypeSerializer,
        ITypeSerializer<HashSet<T>, SequenceDataNode>,
        ITypeSerializer<ImmutableHashSet<T>, SequenceDataNode>,
        ITypeSerializer<FrozenSet<T>, SequenceDataNode>,
        ITypeSerializer<IReadOnlySet<T>, SequenceDataNode>,
        ITypeCopier<HashSet<T>>,
        ITypeCopyCreator<ImmutableHashSet<T>>,
        ITypeCopyCreator<FrozenSet<T>>,
        ITypeCopyCreator<IReadOnlySet<T>>
    {
        #region Read

        HashSet<T> ITypeReader<HashSet<T>, SequenceDataNode>.Read(ISerializationManager serializationManager,
            SequenceDataNode node,
            IDependencyCollection dependencies,
            SerializationHookContext hookCtx,
            ISerializationContext? context,
            ISerializationManager.InstantiationDelegate<HashSet<T>>? instanceProvider)
        {
            var set = instanceProvider != null ? instanceProvider() : new HashSet<T>(node.Sequence.Count);

            foreach (var dataNode in node.Sequence)
            {
                set.Add(serializationManager.Read<T>(dataNode, hookCtx, context));
            }

            return set;
        }

        IReadOnlySet<T> ITypeReader<IReadOnlySet<T>, SequenceDataNode>.Read(ISerializationManager serializationManager,
            SequenceDataNode node,
            IDependencyCollection dependencies,
            SerializationHookContext hookCtx,
            ISerializationContext? context,
            ISerializationManager.InstantiationDelegate<IReadOnlySet<T>>? instanceProvider)
        {
            var set = new HashSet<T>(node.Sequence.Count);

            foreach (var dataNode in node.Sequence)
            {
                set.Add(serializationManager.Read<T>(dataNode, hookCtx, context));
            }

            return set;
        }

        public FrozenSet<T> Read(ISerializationManager serializationManager, SequenceDataNode node, IDependencyCollection dependencies,
            SerializationHookContext hookCtx, ISerializationContext? context = null, ISerializationManager.InstantiationDelegate<FrozenSet<T>>? instanceProvider = null)
        {
            if (instanceProvider != null)
            {
                Log.Warning($"Provided value to a Read-call for a {nameof(FrozenSet<T>)}. Ignoring...");
            }

            var array = new T[node.Sequence.Count];
            var i = 0;
            foreach (var dataNode in node.Sequence)
            {
                array[i++] = serializationManager.Read<T>(dataNode, hookCtx, context);
            }
            return array.ToFrozenSet();
        }

        ImmutableHashSet<T> ITypeReader<ImmutableHashSet<T>, SequenceDataNode>.Read(
            ISerializationManager serializationManager,
            SequenceDataNode node,
            IDependencyCollection dependencies,
            SerializationHookContext hookCtx,
            ISerializationContext? context,
            ISerializationManager.InstantiationDelegate<ImmutableHashSet<T>>? instanceProvider)
        {
            if (instanceProvider != null)
            {
                Log.Warning($"Provided value to a Read-call for a {nameof(ImmutableHashSet<T>)}. Ignoring...");
            }
            var set = ImmutableHashSet.CreateBuilder<T>();

            foreach (var dataNode in node.Sequence)
            {
                set.Add(serializationManager.Read<T>(dataNode, hookCtx, context));
            }

            return set.ToImmutable();
        }

        #endregion

        #region Validate

        public ValidationNode Validate(ISerializationManager serializationManager, SequenceDataNode node,
            IDependencyCollection dependencies, ISerializationContext? context = null)
        {
            return Validate(serializationManager, node, context);
        }

        ValidationNode ITypeValidator<ImmutableHashSet<T>, SequenceDataNode>.Validate(
            ISerializationManager serializationManager,
            SequenceDataNode node, IDependencyCollection dependencies, ISerializationContext? context)
        {
            return Validate(serializationManager, node, context);
        }

        ValidationNode ITypeValidator<HashSet<T>, SequenceDataNode>.Validate(ISerializationManager serializationManager,
            SequenceDataNode node, IDependencyCollection dependencies, ISerializationContext? context)
        {
            return Validate(serializationManager, node, context);
        }

        ValidationNode ITypeValidator<IReadOnlySet<T>, SequenceDataNode>.Validate(ISerializationManager serializationManager,
            SequenceDataNode node, IDependencyCollection dependencies, ISerializationContext? context)
        {
            return Validate(serializationManager, node, context);
        }

        ValidationNode Validate(ISerializationManager serializationManager, SequenceDataNode node,
            ISerializationContext? context)
        {
            var list = new List<ValidationNode>();
            foreach (var elem in node.Sequence)
            {
                list.Add(serializationManager.ValidateNode<T>(elem, context));
            }

            return new ValidatedSequenceNode(list);
        }

        #endregion

        #region Write

        public DataNode Write(ISerializationManager serializationManager, ImmutableHashSet<T> value,
            IDependencyCollection dependencies,
            bool alwaysWrite = false,
            ISerializationContext? context = null)
        {
            return WriteInternal(serializationManager, value, value.Count, alwaysWrite, context);
        }

        public DataNode Write(ISerializationManager serializationManager, FrozenSet<T> value, IDependencyCollection dependencies,
            bool alwaysWrite = false, ISerializationContext? context = null)
        {
            return WriteInternal(serializationManager, value, value.Count, alwaysWrite, context);
        }

        public DataNode Write(ISerializationManager serializationManager, HashSet<T> value,
            IDependencyCollection dependencies, bool alwaysWrite = false,
            ISerializationContext? context = null)
        {
            return WriteInternal(serializationManager, value, value.Count, alwaysWrite, context);
        }

        public DataNode Write(ISerializationManager serializationManager, IReadOnlySet<T> value,
            IDependencyCollection dependencies, bool alwaysWrite = false,
            ISerializationContext? context = null)
        {
            return WriteInternal(serializationManager, value, value.Count, alwaysWrite, context);
        }

        private static DataNode WriteInternal(
            ISerializationManager serializationManager,
            IEnumerable<T> value,
            int count,
            bool alwaysWrite = false,
            ISerializationContext? context = null)
        {
            var sequence = new SequenceDataNode(count);

            foreach (var elem in value)
            {
                sequence.Add(serializationManager.WriteValue(elem, alwaysWrite, context));
            }

            return sequence;
        }

        #endregion

        #region Copy

        public void CopyTo(ISerializationManager serializationManager, HashSet<T> source, ref HashSet<T> target,
            IDependencyCollection dependencies, SerializationHookContext hookCtx, ISerializationContext? context = null)
        {
            target.Clear();
            target.EnsureCapacity(source.Count);

            foreach (var val in source)
            {
                target.Add(serializationManager.CreateCopy(val, hookCtx, context));
            }
        }

        public ImmutableHashSet<T> CreateCopy(ISerializationManager serializationManager, ImmutableHashSet<T> source,
            IDependencyCollection dependencies, SerializationHookContext hookCtx, ISerializationContext? context = null)
        {
            var target = new HashSet<T>(source.Count);

            foreach (var val in source)
            {
                target.Add(serializationManager.CreateCopy(val, hookCtx, context));
            }

            return target.ToImmutableHashSet();
        }

        public IReadOnlySet<T> CreateCopy(ISerializationManager serializationManager, IReadOnlySet<T> source,
            IDependencyCollection dependencies, SerializationHookContext hookCtx, ISerializationContext? context = null)
        {
            var target = new HashSet<T>(source.Count);

            foreach (var val in source)
            {
                target.Add(serializationManager.CreateCopy(val, hookCtx, context));
            }

            return target.ToImmutableHashSet();
        }

        public FrozenSet<T> CreateCopy(ISerializationManager serializationManager, FrozenSet<T> source, IDependencyCollection dependencies,
            SerializationHookContext hookCtx, ISerializationContext? context = null)
        {
            var array = new T[source.Count];
            var i = 0;
            foreach (var val in source)
            {
                array[i++] = serializationManager.CreateCopy(val, hookCtx, context);
            }
            return array.ToFrozenSet();
        }

        #endregion
    }
}
