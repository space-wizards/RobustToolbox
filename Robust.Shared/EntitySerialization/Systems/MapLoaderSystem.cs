using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.Extensions.ObjectPool;
using Robust.Shared.Configuration;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Log;
using Robust.Shared.Map.Components;
using Robust.Shared.Map.Events;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Threading;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using SharpZstd.Interop;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Robust.Shared.EntitySerialization.Systems;

/// <summary>
/// This class provides methods for saving and loading maps and grids.
/// </summary>
/// <remarks>
/// The save & load methods are basically wrappers around <see cref="EntitySerializer"/> and
/// <see cref="EntityDeserializer"/>, which can be used for more control over serialization.
/// </remarks>
public sealed partial class MapLoaderSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private IParallelManager _parallel = default!;
    [Dependency] private IResourceManager _resourceManager = default!;
    [Dependency] private IDependencyCollection _dependency = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _xform = default!;

    [Dependency] private EntityQuery<MapComponent> _mapQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    /// <summary>
    /// File extension that represents a compressed save file of entities.
    /// The data inside is a ZStd compressed YAML file with a single mapping data node.
    /// </summary>
    public const string SaveExtension = "rtsave";

    private ObjectPool<ZStdCompressionContext> _zStdContexts = default!;

    /// <summary>
    /// A dictionary of file paths that are being saved and wait handles of the jobs that save them.
    /// </summary>
    private readonly Dictionary<ResPath, WaitHandle?> _savingHandlers = new();

    /// <summary>
    /// A queue of events that will be raised after the save job was finished.
    /// </summary>
    private readonly ConcurrentQueue<AfterSerializationWriteEvent> _writeEventQueue = new();

    public override void Initialize()
    {
        base.Initialize();
        _zStdContexts = new DefaultObjectPool<ZStdCompressionContext>(new ZStdPolicy(_config));
    }

    public override void Shutdown()
    {
        base.Shutdown();

        // Wait for all jobs to finish.
        var handles = _savingHandlers.Values.ToArray();
        foreach (var handle in handles)
        {
            handle?.WaitOne();
        }

        DebugTools.Assert(_savingHandlers.Count == 0);
        _writeEventQueue.Clear();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        while (_writeEventQueue.TryDequeue(out var ev))
        {
            RaiseLocalEvent(ev);
        }
    }

    public void WriteNow(ResPath path, MappingDataNode data)
    {
        Log.Info($"Saving serialized results to {path}");

        var stopwatch = new RStopwatch();
        stopwatch.Start();

        path = path.ToRootedPath();
        _resourceManager.UserData.CreateDir(path.Directory);

        if (path.Extension == SaveExtension)
        {
            using var writer = _resourceManager.UserData.OpenWrite(path);
            WriteCompressedZStd(writer, data, _zStdContexts);
        }
        else
        {
            using var writer = _resourceManager.UserData.OpenWriteText(path);
            WriteYaml(writer, data);
        }

        Log.Info($"Saved serialized results to {path} in {stopwatch.Elapsed}");
    }

    /// <summary>
    /// Generic method that writes a YAML data node into a file.
    /// If the file has a special extension, the contents will be compressed using ZSTD,
    /// otherwise it will be written as plain text.
    /// </summary>
    /// <remarks>This is a variation that doesn't run on a separate thread,
    /// do not use this on the main thread while the main game is running or else it will lead to stuttering.</remarks>
    /// <param name="path">Path to a file.</param>
    /// <param name="data">Mapping data node to write.</param>
    /// <param name="parallel">If true, writing will be happening on the background thread.</param>
    public void Write(ResPath path, MappingDataNode data, bool parallel)
    {
        if (!parallel)
        {
            WriteNow(path, data);
            return;
        }

        lock (_savingHandlers)
        {
            if (_savingHandlers.ContainsKey(path))
            {
                // Either some admin is spamming with these commands, or the code works wrong.
                Log.Error($"Tried to write to a file {path} which is already being saved!");
                return;
            }

            var job = new SaveSerializedJob(this)
            {
                Path = path,
                Data = data,
            };

            _savingHandlers.Add(path, null);

            var handler = _parallel.Process(job);

            if (_savingHandlers.ContainsKey(path))
                _savingHandlers[path] = handler;
        }
    }

    /// <summary>
    /// Writes a YAML data node into a file as plain text.
    /// </summary>
    /// <param name="target">The target text writer.</param>
    /// <param name="data">Mapping data node to write into the specified text writer.</param>
    private static void WriteYaml(TextWriter target, MappingDataNode data)
    {
        var document = new YamlDocument(data.ToYaml());
        var stream = new YamlStream {document};
        stream.Save(new YamlMappingFix(new Emitter(target)), false);
    }

    /// <summary>
    /// Compresses a YAML data node using ZStd compression.
    /// </summary>
    /// <param name="target">Target stream to write in.</param>
    /// <param name="data">Mapping data node to compress into the specified path.</param>
    /// <param name="zStdContexts">ZStd context object pool to use for compression.</param>
    private static void WriteCompressedZStd(Stream target, MappingDataNode data, ObjectPool<ZStdCompressionContext> zStdContexts)
    {
        using var uncompressedStream = new MemoryStream(Encoding.UTF8.GetBytes(data.ToString()));

        if (!uncompressedStream.TryGetBuffer(out var uncompressed))
        {
            uncompressed = new ArraySegment<byte>(uncompressedStream.ToArray());
        }

        var bound = ZStd.CompressBound(uncompressed.Count);
        var buf = ArrayPool<byte>.Shared.Rent(4 + bound);
        try
        {
            // Write the uncompressed length into the first 4 bytes
            BitConverter.TryWriteBytes(buf.AsSpan(0, 4), uncompressed.Count);

            var compressedLength = zStdContexts
                .Get()
                .Compress2(
                buf.AsSpan(4, bound),
                uncompressed.AsSpan());

            target.Write(buf, 0, 4 + compressedLength);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buf);
        }
    }

    public bool TryReadFile(ResPath file, [NotNullWhen(true)] out MappingDataNode? data)
    {
        var resPath = file.ToRootedPath();
        data = null;

        if (file.Extension == SaveExtension)
        {
            if (!TryGetStream(file, out var fileStream))
                return false;

            Log.Info($"Loading file: {resPath}");
            return TryReadCompressedFile(fileStream, Log, out data);
        }

        if (!TryGetReader(resPath, out var reader))
            return false;

        Log.Info($"Loading file: {resPath}");
        return TryReadFile(reader, Log, out data);
    }

    private static bool TryReadFile(TextReader reader, ISawmill log, [NotNullWhen(true)] out MappingDataNode? data)
    {
        data = null;

        var stopwatch = new RStopwatch();
        stopwatch.Start();

        using var textReader = reader;
        var documents = DataNodeParser.ParseYamlStream(reader).ToArray();
        log?.Debug($"Loaded yml stream in {stopwatch.Elapsed}");

        // Yes, logging errors in a "try" method is kinda shit, but it was throwing exceptions when I found it and it does
        // make sense to at least provide some kind of feedback for why it failed.
        switch (documents.Length)
        {
            case < 1:
                log?.Error("Stream has no YAML documents.");
                return false;
            case > 1:
                log?.Error("Stream too many YAML documents. Map files store exactly one.");
                return false;
            default:
                data = (MappingDataNode) documents[0].Root;
                return true;
        }
    }

    /// <summary>
    /// Tries to read a ZSTD compressed save file from a file path.
    /// </summary>
    /// <param name="fileStream">The target file stream to decompress and read.</param>
    /// <param name="log">Logger instance to use.</param>
    /// <param name="data">The decompressed map data.</param>
    /// <returns>True if the file was read successfully.</returns>
    private static bool TryReadCompressedFile(Stream fileStream, ISawmill log, [NotNullWhen(true)] out MappingDataNode? data)
    {
        data = null;
        var intBuf = new byte[4];

        using (fileStream)
        {
            fileStream.ReadExactly(intBuf);
            var uncompressedSize = BitConverter.ToInt32(intBuf);

            using var decompressStream = new ZStdDecompressStream(fileStream, false);

            using var decompressedStream = new MemoryStream(uncompressedSize);
            decompressStream.CopyTo(decompressedStream);
            decompressedStream.Position = 0;

            DebugTools.Assert(uncompressedSize == decompressedStream.Length);

            using var reader = new StreamReader(decompressedStream);
            return TryReadFile(reader, log, out data);
        }
    }

    private bool TryGetReader(ResPath resPath, [NotNullWhen(true)] out TextReader? reader)
    {
        if (_resourceManager.UserData.Exists(resPath))
        {
            // Log warning if file exists in both user and content data.
            if (_resourceManager.ContentFileExists(resPath))
                Log.Warning("Reading map user data instead of content");

            reader = _resourceManager.UserData.OpenText(resPath);
            return true;
        }

        if (_resourceManager.TryContentFileRead(resPath, out var contentReader))
        {
            reader = new StreamReader(contentReader);
            return true;
        }

        Log.Error($"File not found: {resPath}");
        reader = null;
        return false;
    }

    private bool TryGetStream(ResPath resPath, [NotNullWhen(true)] out Stream? stream)
    {
        if (_resourceManager.UserData.Exists(resPath))
        {
            // Log warning if file exists in both user and content data.
            if (_resourceManager.ContentFileExists(resPath))
                Log.Warning("Reading map user data instead of content");

            stream = _resourceManager.UserData.OpenRead(resPath);
            return true;
        }

        if (_resourceManager.TryContentFileRead(resPath, out stream))
            return true;

        Log.Error($"File not found: {resPath}");
        stream = null;
        return false;
    }

    /// <summary>
    /// Helper method for deleting all loaded entities.
    /// </summary>
    public void Delete(LoadResult result)
    {
        foreach (var uid in result.Maps)
        {
            Del(uid);
        }

        foreach (var uid in result.Orphans)
        {
            Del(uid);
        }

        foreach (var uid in result.Entities)
        {
            Del(uid);
        }

        foreach (var uid in result.NullspaceEntities)
        {
            Del(uid);
        }
    }

    private record struct SaveSerializedJob(MapLoaderSystem System) : IRobustJob
    {
        public MappingDataNode Data = default!;
        public ResPath Path = new();

        public readonly MapLoaderSystem System = System;

        public void Execute()
        {
            try
            {
                System.WriteNow(Path, Data);
                System._writeEventQueue.Enqueue(new AfterSerializationWriteEvent(Path));
            }
            finally
            {
                lock (System._savingHandlers)
                {
                    System._savingHandlers.Remove(Path);
                }
            }
        }
    }

    private sealed class ZStdPolicy(IConfigurationManager configMan) : PooledObjectPolicy<ZStdCompressionContext>
    {
        public override ZStdCompressionContext Create()
        {
            var context = new ZStdCompressionContext();
            context.SetParameter(ZSTD_cParameter.ZSTD_c_compressionLevel, configMan.GetCVar(CVars.MapSavesCompressLevel));
            return context;
        }

        public override bool Return(ZStdCompressionContext context)
        {
            context.SetParameter(ZSTD_cParameter.ZSTD_c_compressionLevel, configMan.GetCVar(CVars.MapSavesCompressLevel));
            return true;
        }
    }
}
