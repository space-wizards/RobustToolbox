using NetSerializer;
using Robust.Shared.IoC;
using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using System.Threading;
using System.Threading.Tasks;
using Robust.Shared.Log;
using Robust.Shared.Maths;
using Robust.Shared.Reflection;
using Robust.Shared.Utility;

namespace Robust.Shared.Serialization
{
    internal abstract partial class RobustSerializer : IRobustSerializerInternal
    {
        [Dependency] private IReflectionManager _reflectionManager = default!;
        [Dependency] private IConfigurationManager _configuration = default!;
        [Dependency] protected IRobustMappedStringSerializer MappedStringSerializer = default!;
        [Dependency] private ILogManager _logManager = default!;
        [Dependency] private INetValidationManager _netValidation = default!;
        [Dependency] private IEntityManager _entityManager = default!;

        private readonly Dictionary<Type, Dictionary<string, Type?>> _cachedSerialized = new();

        private ISawmill LogSzr = default!;


        private Serializer _serializer = default!;

        private HashSet<Type> _serializableTypes = default!;
        private FrozenDictionary<uint, Type> _serializedTypeIds = FrozenDictionary<uint, Type>.Empty;
        private bool _initialized;
        private SerializerFloatFlags _floatFlags;

        public IEntityManager EntityManager => _entityManager;

        private static Type[] AlwaysNetSerializable => new[]
        {
            typeof(Vector2i)
        };

        #region Statistics

        private readonly object _largestLock = new();

        private long _largestObjectSerializedBytes;
        private long _bytesSerialized;
        private long _objectsSerialized;
        private long _largestObjectDeserializedBytes;
        private long _bytesDeserialized;
        private long _objectsDeserialized;

        public long LargestObjectSerializedBytes => Interlocked.Read(ref _largestObjectSerializedBytes);

        public Type? LargestObjectSerializedType { get; private set; }

        public long BytesSerialized => Interlocked.Read(ref _bytesSerialized);

        public long ObjectsSerialized => Interlocked.Read(ref _objectsSerialized);

        public long LargestObjectDeserializedBytes => Interlocked.Read(ref _largestObjectDeserializedBytes);

        public Type? LargestObjectDeserializedType { get; private set; }

        public long BytesDeserialized => Interlocked.Read(ref _bytesDeserialized);

        public long ObjectsDeserialized => Interlocked.Read(ref _objectsDeserialized);

        #endregion

        public SerializerFloatFlags FloatFlags
        {
            get => _floatFlags;
            set
            {
                if (_initialized)
                    throw new InvalidOperationException("Already initialized!");

                _floatFlags = value;
            }
        }

        public void Initialize()
        {
            if (_initialized)
                throw new InvalidOperationException("Already initialized!");

            _initialized = true;

            var types = _reflectionManager.FindTypesWithAttribute<NetSerializableAttribute>()
                .OrderBy(x => x.FullName, StringComparer.InvariantCulture)
                .ToList();

#if DEBUG
            // confirm only shared types are marked for serialization, no client & server only types
            foreach (var type in types)
            {
                if (type.Assembly.FullName!.Contains("Server"))
                {
                    throw new InvalidOperationException($"Type {type} is server specific but has a NetSerializableAttribute!");
                }

                if (type.Assembly.FullName.Contains("Client"))
                {
                    throw new InvalidOperationException($"Type {type} is client specific but has a NetSerializableAttribute!");
                }
            }
#endif

            LogSzr = _logManager.GetSawmill("szr");
            types.AddRange(AlwaysNetSerializable);
            types.Add(typeof(Vector2));

            MappedStringSerializer.Initialize();

            var settings = new Settings
            {
                MaxCollectionLength = Math.Max(0, _configuration.GetCVar(CVars.NetSerializerMaxCollectionLength)),
                CustomTypeSerializers = new[]
                {
                    MappedStringSerializer.TypeSerializer,
                    new NetMathSerializer(),
                    new NetBitArraySerializer(),
                    new NetComponentDeltaStateSerializer(),
                    new NetFormattedStringSerializer(),
                    new NetUnsafeFloatSerializer(),
                }
            };

            if ((_floatFlags & SerializerFloatFlags.RemoveReadNan) != 0)
            {
                settings.CustomTypeSerializers =
                [
                    ..settings.CustomTypeSerializers,
                    // This replaces NetSerializer's default serializer.
                    new NetSafeFloatSerializer()
                ];
            }

            _serializer = new Serializer(types, settings);
            var typeMap = _serializer.GetTypeMap();
            _serializableTypes = new HashSet<Type>(typeMap.Keys);
            _serializedTypeIds = typeMap.ToFrozenDictionary(pair => pair.Value, pair => pair.Key);
            _netValidation.RegisterTypes(_serializableTypes);
            LogSzr.Info($"Serializer Types Hash: {_serializer.GetSHA256()}");
        }

        /// <summary>
        /// Compiles the deserializers of every type on a background thread.
        /// This avoids the initial stutter whenever new types come in via networking.
        /// </summary>
        internal void WarmupNetReaders()
        {
            Task.Run(() =>
            {
                try
                {
                    var sw = Stopwatch.StartNew();
                    _serializer.WarmUpReaders();
                    LogSzr.Info($"Warmed up deserializers in {sw.Elapsed}");
                }
                catch (Exception e)
                {
                    LogSzr.Error($"Failed to warm up deserializers: {e}");
                }
            });
        }

        public byte[] GetSerializableTypesHash() => Convert.FromHexString(_serializer.GetSHA256());
        public string GetSerializableTypesHashString() => _serializer.GetSHA256();

        internal void GetHashManifest(Stream stream, bool writeNewline=false)
        {
            _serializer.GetHashManifest(stream, writeNewline);
        }

        public (byte[] Hash, byte[] Package) GetStringSerializerPackage() => MappedStringSerializer.GeneratePackage();

        public Dictionary<Type, uint> GetTypeMap() => _serializer.GetTypeMap();

        public void Serialize(Stream stream, object toSerialize)
        {
            var start = StartMeasureStats(stream);
            _serializer.Serialize(stream, toSerialize);
            ValidateSerialized(stream, start, toSerialize);
            EndMeasureSerialize(stream, start, toSerialize.GetType());
        }

        public void SerializeDirect<T>(Stream stream, T toSerialize)
        {
            DebugTools.Assert(toSerialize == null || typeof(T) == toSerialize.GetType(),
                "Object must be of exact type specified in the generic parameter.");

            var start = StartMeasureStats(stream);
            _serializer.SerializeDirect(stream, toSerialize);
            EndMeasureSerialize(stream, start, typeof(T));
        }

        public T Deserialize<T>(Stream stream)
            => (T) Deserialize(stream);

        public void DeserializeDirect<T>(Stream stream, out T value)
        {
            var start = StartMeasureStats(stream);
            _serializer.DeserializeDirect(stream, out value);
            _netValidation.ValidateObject(value);
            EndMeasureDeserialize(stream, start, typeof(T));
        }

        public object Deserialize(Stream stream)
        {
            var start = StartMeasureStats(stream);
            var result = _serializer.Deserialize(stream);
            ValidateSerialized(stream, start, result);
            EndMeasureDeserialize(stream, start, result.GetType());

            return result;
        }

        public bool TryGetSerializedType(Stream stream, [NotNullWhen(true)] out Type? type)
        {
            if (!stream.CanSeek)
                throw new ArgumentException("Stream must be seekable.", nameof(stream));

            var position = stream.Position;

            try
            {
                Primitives.ReadPrimitive(stream, out uint id);
                return _serializedTypeIds.TryGetValue(id, out type);
            }
            finally
            {
                stream.Position = position;
            }
        }

        public void ValidateSerializedSize(Type type, int bytes)
        {
            _netValidation.ValidateSerializedSize(type, bytes);
        }

        public bool CanSerialize(Type type)
            => _serializableTypes.Contains(type);

        /// <inheritdoc />
        public Type? FindSerializedType(Type assignableType, string serializedTypeName)
        {
            if (!_cachedSerialized.TryGetValue(assignableType, out var assigned))
            {
                assigned = new Dictionary<string, Type?>();
                _cachedSerialized[assignableType] = assigned;
            }

            if (assigned.TryGetValue(serializedTypeName, out var resolved))
                return resolved;

            assigned[serializedTypeName] = null;
            return null;
        }

        private void ValidateSerialized(Stream stream, long start, object value)
        {
            if (stream.CanSeek)
                _netValidation.ValidateObject(value, (int) (stream.Position - start));
            else
                _netValidation.ValidateObject(value);
        }

        private static long StartMeasureStats(Stream stream)
        {
            return stream.CanSeek ? stream.Position : 0;
        }

        private void EndMeasureDeserialize(Stream stream, long start, Type type)
        {
            Interlocked.Increment(ref _objectsDeserialized);

            if (!stream.CanSeek)
                return;

            var byteCount = stream.Position - start;
            Interlocked.Add(ref _bytesDeserialized, byteCount);

            if (byteCount <= Interlocked.Read(ref _largestObjectDeserializedBytes))
                return;

            lock (_largestLock)
            {
                if (byteCount <= _largestObjectDeserializedBytes)
                    return;

                Interlocked.Exchange(ref _largestObjectDeserializedBytes, byteCount);
                LargestObjectDeserializedType = type;
            }
        }

        private void EndMeasureSerialize(Stream stream, long start, Type type)
        {
            Interlocked.Increment(ref _objectsSerialized);

            if (!stream.CanSeek)
                return;

            var byteCount = stream.Position - start;
            Interlocked.Add(ref _bytesSerialized, byteCount);

            if (byteCount <= Interlocked.Read(ref _largestObjectSerializedBytes))
                return;

            lock (_largestLock)
            {
                if (byteCount <= _largestObjectSerializedBytes)
                    return;

                Interlocked.Exchange(ref _largestObjectSerializedBytes, byteCount);
                LargestObjectSerializedType = type;
            }
        }
    }
}
