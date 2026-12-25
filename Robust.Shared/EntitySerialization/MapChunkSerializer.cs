using System;
using System.Collections.Generic;
using System.IO;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Manager.Attributes;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Validation;
using Robust.Shared.Serialization.Markdown.Value;
using Robust.Shared.Serialization.TypeSerializers.Interfaces;
using Robust.Shared.Utility;

namespace Robust.Shared.EntitySerialization;

[TypeSerializer]
internal sealed class MapChunkSerializer : ITypeSerializer<MapChunk, MappingDataNode>, ITypeCopyCreator<MapChunk>
{
    public ValidationNode Validate(
        ISerializationManager serializationManager,
        MappingDataNode node,
        IDependencyCollection dependencies,
        ISerializationContext? context = null)
    {
        throw new NotImplementedException();
    }

    public MapChunk Read(ISerializationManager serializationManager, MappingDataNode node,
        IDependencyCollection dependencies,
        SerializationHookContext hookCtx,
        ISerializationContext? context = null,
        ISerializationManager.InstantiationDelegate<MapChunk>? instantiationDelegate = null)
    {
        var ind = serializationManager.Read<Vector2i>(node["ind"], hookCtx, context)!;
        var tileNode = (ValueDataNode)node["tiles"];
        var tileBytes = Convert.FromBase64String(tileNode.Value);

        using var stream = new MemoryStream(tileBytes);
        using var reader = new BinaryReader(stream);

        var mapSystem = dependencies.Resolve<IEntityManager>().System<SharedMapSystem>();
        mapSystem.SuppressOnTileChanged = true;

        ushort size = 16;

        // TODO: This should be on the context I think?
        if (node.TryGet("size", out ValueDataNode? sizeNode))
            size = serializationManager.Read<ushort>(sizeNode, context)!;

        var chunk = instantiationDelegate != null ? instantiationDelegate() : new MapChunk(ind.X, ind.Y, size);

        IReadOnlyDictionary<int, string>? tileMap = null;

        if (context is EntityDeserializer serContext)
            tileMap = serContext.TileMap;

        if (tileMap == null)
        {
            throw new InvalidOperationException(
                $"Someone tried deserializing a gridchunk before deserializing the tileMap.");
        }

        chunk.SuppressCollisionRegeneration = true;

        var tileDefinitionManager = dependencies.Resolve<ITileDefinitionManager>();

        node.TryGetValue("version", out var versionNode);
        var version = ((ValueDataNode?) versionNode)?.AsInt() ?? 1;

        // Old map files will throw an error if they do not have a rotation/mirror byte stored.
        if (version >= 8)
        {
            for (ushort y = 0; y < chunk.ChunkSize; y++)
            {
                for (ushort x = 0; x < chunk.ChunkSize; x++)
                {
                    TileLayerData ReadLayer()
                    {
                        var lid = reader.ReadInt32();
                        var lflags = reader.ReadByte();
                        var lvariant = reader.ReadByte();
                        var lrot = reader.ReadByte();
                        var lalpha = reader.ReadByte();
                        if (lid == 0)
                            return new TileLayerData(Tile.Empty, lalpha == 0 ? (byte)255 : lalpha);
                        var lName = tileMap[lid];
                        lid = tileDefinitionManager[lName].TileId;
                        return new TileLayerData(lid, lflags, lvariant, lrot, lalpha);
                    }

                    // Sirius v8: surface + lower + onsurface + roof (8 bytes each).
                    var surface = ReadLayer();
                    var lower = ReadLayer();
                    var onSurface = ReadLayer();
                    var roof = ReadLayer();
                    chunk.TrySetTile(x, y, surface.ToTile(), out _, out _, lower, onSurface, roof);
                    // Sirius: restore surface alpha.
                    if (surface.Alpha != 255 && !surface.IsEmpty)
                    {
                        // Set via layer API path to store alpha.
                        chunk.TrySetTileLayer(x, y, TileLayer.Surface, surface, out _);
                    }
                }
            }
        }
        else if (version >= 7)
        {
            for (ushort y = 0; y < chunk.ChunkSize; y++)
            {
                for (ushort x = 0; x < chunk.ChunkSize; x++)
                {
                    var id = reader.ReadInt32();
                    var flags = reader.ReadByte();
                    var variant = reader.ReadByte();
                    var rotationMirroring = reader.ReadByte();

                    var defName = tileMap[id];
                    id = tileDefinitionManager[defName].TileId;

                    var tile = new Tile(id, flags, variant, rotationMirroring);
                    chunk.TrySetTile(x, y, tile, out _, out _);
                }
            }
        }
        else
        {
            for (ushort y = 0; y < chunk.ChunkSize; y++)
            {
                for (ushort x = 0; x < chunk.ChunkSize; x++)
                {
                    var id = version < 6 ? reader.ReadUInt16() : reader.ReadInt32();
                    var flags = reader.ReadByte();
                    var variant = reader.ReadByte();

                    var defName = tileMap[id];
                    id = tileDefinitionManager[defName].TileId;

                    var tile = new Tile(id, flags, variant);
                    chunk.TrySetTile(x, y, tile, out _, out _);
                }
            }
        }

        chunk.SuppressCollisionRegeneration = false;
        mapSystem.SuppressOnTileChanged = false;

        return chunk;
    }

    public DataNode Write(ISerializationManager serializationManager, MapChunk value,
        IDependencyCollection dependencies, bool alwaysWrite = false,
        ISerializationContext? context = null)
    {
        DebugTools.Assert(value.FilledTiles > 0, "Attempting to write an empty chunk");
        var root = new MappingDataNode();
        var ind = new ValueDataNode($"{value.X},{value.Y}");
        root.Add("ind", ind);

        var gridNode = new ValueDataNode();
        root.Add("tiles", gridNode);

        root.Add("version", new ValueDataNode("8"));

        gridNode.Value = SerializeTiles(value, context as EntitySerializer);

        return root;
    }

    private static string SerializeTiles(MapChunk chunk, EntitySerializer? serializer)
    {
        // Sirius: v8 stores surface + Lower + OnSurface + Roof. 8 bytes per layer, 4 layers.
        const int layerSize = 8; // int32 tileId + flags + variant + rotationMirroring + alpha
        const int structSize = layerSize * 4;

        var nTiles = chunk.ChunkSize * chunk.ChunkSize * structSize;
        var barr = new byte[nTiles];

        using (var stream = new MemoryStream(barr))
        using (var writer = new BinaryWriter(stream))
        {
            void WriteLayer(TileLayerData layer)
            {
                if (serializer == null)
                {
                    writer.Write(layer.TypeId);
                }
                else
                {
                    writer.Write(layer.IsEmpty ? 0 : serializer.GetYamlTileId(layer.TypeId));
                }
                writer.Write((byte) layer.Flags);
                writer.Write(layer.Variant);
                writer.Write(layer.RotationMirroring);
                writer.Write(layer.Alpha);
            }

            for (ushort y = 0; y < chunk.ChunkSize; y++)
            {
                for (ushort x = 0; x < chunk.ChunkSize; x++)
                {
                    var tile = chunk.GetTile(x, y);
                    // Sirius: preserve surface alpha (stored separately in MapChunk).
                    WriteLayer(chunk.GetTileLayer(x, y, TileLayer.Surface));
                    WriteLayer(chunk.GetLower(x, y));
                    WriteLayer(chunk.GetOnSurface(x, y));
                    WriteLayer(chunk.GetRoof(x, y));
                }
            }
        }

        return Convert.ToBase64String(barr);
    }

    public MapChunk CreateCopy(
        ISerializationManager serializationManager,
        MapChunk source,
        IDependencyCollection dependencies,
        SerializationHookContext hookCtx,
        ISerializationContext? context = null)
    {
        var mapSystem = dependencies.Resolve<IEntityManager>().System<SharedMapSystem>();
        mapSystem.SuppressOnTileChanged = true;
        var chunk = new MapChunk(source.X, source.Y, source.ChunkSize)
        {
            SuppressCollisionRegeneration = true
        };

        for (ushort y = 0; y < chunk.ChunkSize; y++)
        {
            for (ushort x = 0; x < chunk.ChunkSize; x++)
            {
                chunk.TrySetTile(x, y, source.GetTile(x, y), out _, out _,
                    source.GetLower(x, y), source.GetOnSurface(x, y), source.GetRoof(x, y));
                // Sirius: preserve surface alpha in copy path.
                var surface = source.GetTileLayer(x, y, TileLayer.Surface);
                if (surface.Alpha != 255)
                    chunk.SetSurfaceAlpha(x, y, surface.Alpha);
            }
        }

        mapSystem.SuppressOnTileChanged = false;
        chunk.SuppressCollisionRegeneration = false;

        return chunk;
    }
}
