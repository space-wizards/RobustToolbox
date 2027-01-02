using System;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Utility;

namespace Robust.Shared.GameObjects;

public abstract partial class SharedMapSystem
{
    /// <summary>
    ///     Replaces a single tile inside of the chunk.
    /// </summary>
    /// <param name="xIndex">The X tile index relative to the chunk.</param>
    /// <param name="yIndex">The Y tile index relative to the chunk.</param>
    /// <param name="tile">The new tile to insert.</param>
    internal bool SetChunkTile(EntityUid uid, MapGridComponent grid, MapChunk chunk, ushort xIndex, ushort yIndex, Tile tile, out Tile oldTile)
    {
        return SetChunkTile(uid, grid, chunk, xIndex, yIndex, tile, out oldTile, out _);
    }

    /// <summary>
    ///     Replaces a single tile inside of the chunk.
    /// </summary>
    /// <param name="xIndex">The X tile index relative to the chunk.</param>
    /// <param name="yIndex">The Y tile index relative to the chunk.</param>
    /// <param name="tile">The new tile to insert.</param>
    internal bool SetChunkTile(EntityUid uid, MapGridComponent grid, MapChunk chunk, ushort xIndex, ushort yIndex, Tile tile, out Tile oldTile, out bool shapeChanged)
    {
        if (!chunk.TrySetTile(xIndex, yIndex, tile, out oldTile, out shapeChanged))
            return false;

        var tileIndices = new Vector2i(xIndex, yIndex);
        OnTileModified(uid, grid, chunk, tileIndices, tile, oldTile, shapeChanged);
        return true;
    }

    // Sirius: layered tile set.
    internal bool SetChunkTileLayer(EntityUid uid, MapGridComponent grid, MapChunk chunk, ushort xIndex, ushort yIndex,
        TileLayer layer, TileLayerData data, out TileLayerData oldData, out bool shapeChanged)
    {
        shapeChanged = false;
        var oldCollision = chunk.GetCollisionTileData(xIndex, yIndex);
        if (!chunk.TrySetTileLayer(xIndex, yIndex, layer, data, out oldData))
            return false;

        var newCollision = chunk.GetCollisionTileData(xIndex, yIndex);
        shapeChanged = oldCollision.IsEmpty != newCollision.IsEmpty;
        var tileIndices = new Vector2i(xIndex, yIndex);
        // Use surface tile as the event payload for compatibility.
        var surface = chunk.GetTile(xIndex, yIndex);
        OnTileModified(uid, grid, chunk, tileIndices, surface, surface, shapeChanged);
        return true;
    }
}
