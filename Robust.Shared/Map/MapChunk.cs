using System;
using System.Collections.Generic;
using System.Diagnostics;
using JetBrains.Annotations;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Dynamics;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using Robust.Shared.ViewVariables;

namespace Robust.Shared.Map
{
    /// <summary>
    ///     A square section of a <see cref="MapGridComponent"/>.
    /// </summary>
    internal sealed class MapChunk
    {
        /// <summary>
        /// New SnapGrid cells are allocated with this capacity.
        /// </summary>
        private const int SnapCellStartingCapacity = 1;

        private readonly Vector2i _gridIndices;

        [ViewVariables] internal readonly Tile[,] Tiles;
        private readonly SnapGridCell[,] _snapGrid;

        // Sirius: optional per-cell overlay layers. Surface remains in Tiles for compatibility.
        private byte[,]? _surfaceAlpha;
        private TileLayerData[,]? _lowerLayer;
        private TileLayerData[,]? _onSurfaceLayer;
        private TileLayerData[,]? _roofLayer;

        /// <summary>
        /// Keeps a running count of the number of filled tiles in this chunk.
        /// </summary>
        /// <remarks>
        /// This will always be between 1 and <see cref="ChunkSize"/>^2.
        /// </remarks>
        [ViewVariables]
        internal int FilledTiles { get; set; }

        /// <summary>
        /// Chunk-local AABB of this chunk.
        /// </summary>
        [ViewVariables]
        public Box2i CachedBounds { get; set; }

        [ViewVariables]
        internal HashSet<string> Fixtures = new();

        /// <summary>
        /// The last game simulation tick that a tile on this chunk was modified.
        /// </summary>
        [ViewVariables]
        public GameTick LastTileModifiedTick { get; set; }

        /// <summary>
        /// Setting this property to <see langword="true"/> suppresses collision regeneration on the chunk until the
        /// property is set to <see langword="false"/>.
        /// </summary>
        public bool SuppressCollisionRegeneration { get; set; }

        /// <summary>
        ///     Constructs an instance of a MapChunk.
        /// </summary>
        /// <param name="x"></param>
        /// <param name="y"></param>
        /// <param name="chunkSize"></param>
        public MapChunk(int x, int y, ushort chunkSize)
        {
            _gridIndices = new Vector2i(x, y);
            ChunkSize = chunkSize;

            Tiles = new Tile[ChunkSize, ChunkSize];
            _snapGrid = new SnapGridCell[ChunkSize, ChunkSize];
        }

        /// <summary>
        ///     The number of tiles per side of the square chunk.
        /// </summary>
        public ushort ChunkSize { get; }

        /// <summary>
        ///     The X index of this chunk inside the <see cref="MapGridComponent"/>.
        /// </summary>
        public int X => _gridIndices.X;

        /// <summary>
        ///     The Y index of this chunk inside the <see cref="MapGridComponent"/>.
        /// </summary>
        public int Y => _gridIndices.Y;

        /// <summary>
        ///     The positional indices of this chunk in the <see cref="MapGridComponent"/>.
        /// </summary>
        public Vector2i Indices => _gridIndices;

        /// <summary>
        /// Returns the tile at the given chunk indices.
        /// </summary>
        /// <param name="xIndex">The X tile index relative to the chunk origin.</param>
        /// <param name="yIndex">The Y tile index relative to the chunk origin.</param>
        /// <returns></returns>
        /// <exception cref="ArgumentOutOfRangeException">The index is less than or greater than the size of the chunk.</exception>
        public Tile GetTile(ushort xIndex, ushort yIndex)
        {

            if (xIndex >= ChunkSize)
                throw new ArgumentOutOfRangeException(nameof(xIndex), "Tile indices out of bounds.");

            if (yIndex >= ChunkSize)
                throw new ArgumentOutOfRangeException(nameof(yIndex), "Tile indices out of bounds.");

            return Tiles[xIndex, yIndex];
        }

        public Tile GetTile(Vector2i indices)
        {
            return Tiles[indices.X, indices.Y];
        }

        /// <summary>
        ///     Transforms Tile indices relative to the grid into tile indices relative to this chunk.
        /// </summary>
        /// <param name="gridTile">Tile indices relative to the grid.</param>
        /// <returns>Tile indices relative to this chunk.</returns>
        public Vector2i GridTileToChunkTile(Vector2i gridTile)
        {
            var x = MathHelper.Mod(gridTile.X, ChunkSize);
            var y = MathHelper.Mod(gridTile.Y, ChunkSize);
            return new Vector2i(x, y);
        }

        /// <summary>
        ///     Translates chunk tile indices to grid tile indices.
        /// </summary>
        /// <param name="chunkTile">The indices relative to the chunk origin.</param>
        /// <returns>The indices relative to the grid origin.</returns>
        public Vector2i ChunkTileToGridTile(Vector2i chunkTile)
        {
            return chunkTile + _gridIndices * ChunkSize;
        }

        /// <summary>
        /// Returns the anchored cell at the given tile indices.
        /// </summary>
        public IEnumerable<EntityUid> GetSnapGridCell(ushort xCell, ushort yCell)
        {
            if (xCell >= ChunkSize)
                throw new ArgumentOutOfRangeException(nameof(xCell), "Tile indices out of bounds.");

            if (yCell >= ChunkSize)
                throw new ArgumentOutOfRangeException(nameof(yCell), "Tile indices out of bounds.");

            var cell = _snapGrid[xCell, yCell];
            var list = cell.Center;

            if (list == null)
            {
                return Array.Empty<EntityUid>();
            }

            return list;
        }

        internal List<EntityUid>? GetSnapGrid(ushort xCell, ushort yCell)
        {
            if (xCell >= ChunkSize)
                throw new ArgumentOutOfRangeException(nameof(xCell), "Tile indices out of bounds.");

            if (yCell >= ChunkSize)
                throw new ArgumentOutOfRangeException(nameof(yCell), "Tile indices out of bounds.");

            var cell = _snapGrid[xCell, yCell];
            return cell.Center;
        }

        /// <summary>
        /// Adds an entity to the anchor cell at the given tile indices.
        /// </summary>
        public void AddToSnapGridCell(ushort xCell, ushort yCell, EntityUid euid)
        {
            if (xCell >= ChunkSize)
                throw new ArgumentOutOfRangeException(nameof(xCell), "Tile indices out of bounds.");

            if (yCell >= ChunkSize)
                throw new ArgumentOutOfRangeException(nameof(yCell), "Tile indices out of bounds.");

            ref var cell = ref _snapGrid[xCell, yCell];
            cell.Center ??= new List<EntityUid>(SnapCellStartingCapacity);

            DebugTools.Assert(!cell.Center.Contains(euid));
            cell.Center.Add(euid);
        }

        /// <summary>
        /// Removes an entity from the anchor cell at the given tile indices.
        /// </summary>
        public void RemoveFromSnapGridCell(ushort xCell, ushort yCell, EntityUid euid)
        {
            if (xCell >= ChunkSize)
                throw new ArgumentOutOfRangeException(nameof(xCell), "Tile indices out of bounds.");

            if (yCell >= ChunkSize)
                throw new ArgumentOutOfRangeException(nameof(yCell), "Tile indices out of bounds.");

            ref var cell = ref _snapGrid[xCell, yCell];
            cell.Center?.Remove(euid);
        }

        /// <inheritdoc />
        public override string ToString()
        {
            return $"Chunk {_gridIndices}";
        }

        private struct SnapGridCell
        {
            public List<EntityUid>? Center;
        }

        /// <summary>
        /// Sets the tile without any callbacks.
        /// Do not call this unless you know what you are doing.
        /// </summary>
        internal bool TrySetTile(ushort xIndex, ushort yIndex, Tile tile, out Tile oldTile, out bool shapeChanged)
        {
            // Sirius: legacy surface-only writes preserve overlay layers and reset surface alpha to opaque.
            var changed = TrySetTile(xIndex, yIndex, tile, out oldTile, out shapeChanged,
                GetLower(xIndex, yIndex), GetOnSurface(xIndex, yIndex), GetRoof(xIndex, yIndex));
            if (changed && _surfaceAlpha != null && _surfaceAlpha[xIndex, yIndex] != 255)
            {
                _surfaceAlpha[xIndex, yIndex] = 255;
                CompactSurfaceAlpha();
            }

            return changed;
        }

        /// <summary>
        /// Sirius: sets the surface tile and optional overlay layers without callbacks.
        /// Collision/shape is driven by the topmost non-roof layer (OnSurface > Surface > Lower).
        /// Chunk lifetime is driven by any data on any layer (including Roof).
        /// </summary>
        internal bool TrySetTile(ushort xIndex, ushort yIndex, Tile tile, out Tile oldTile, out bool shapeChanged,
            TileLayerData lower, TileLayerData onSurface, TileLayerData roof)
        {
            if (xIndex >= ChunkSize)
                throw new ArgumentOutOfRangeException(nameof(xIndex), "Tile indices out of bounds.");

            if (yIndex >= ChunkSize)
                throw new ArgumentOutOfRangeException(nameof(yIndex), "Tile indices out of bounds.");

            shapeChanged = false;

            ref var tileRef = ref Tiles[xIndex, yIndex];
            var oldLower = GetLower(xIndex, yIndex);
            var oldOnSurface = GetOnSurface(xIndex, yIndex);
            var oldRoof = GetRoof(xIndex, yIndex);

            var oldCollision = GetCollisionTileData(tileRef, oldLower, oldOnSurface);
            var newCollision = GetCollisionTileData(tile, lower, onSurface);
            var oldHasAny = !tileRef.IsEmpty || !oldLower.IsEmpty || !oldOnSurface.IsEmpty || !oldRoof.IsEmpty;
            var newHasAny = !tile.IsEmpty || !lower.IsEmpty || !onSurface.IsEmpty || !roof.IsEmpty;

            var layersChanged = !oldLower.Equals(lower) || !oldOnSurface.Equals(onSurface) || !oldRoof.Equals(roof);
            if (tileRef == tile && !layersChanged)
            {
                oldTile = default;
                return false;
            }

            if (oldHasAny != newHasAny)
                FilledTiles += newHasAny ? 1 : -1;

            if (oldCollision.IsEmpty != newCollision.IsEmpty)
                shapeChanged = true;

            DebugTools.Assert(FilledTiles >= 0);

            oldTile = tileRef;
            tileRef = tile;
            TrySetLayerDataInternal(xIndex, yIndex, lower, onSurface, roof);
            ValidateChunk();
            return true;
        }

        internal static TileLayerData GetCollisionTileData(Tile surface, TileLayerData lower, TileLayerData onSurface)
        {
            if (!onSurface.IsEmpty)
                return onSurface;
            if (!surface.IsEmpty)
                return new TileLayerData(surface, 255);
            return lower;
        }

        internal TileLayerData GetCollisionTileData(ushort xIndex, ushort yIndex)
        {
            return GetCollisionTileData(Tiles[xIndex, yIndex], GetLower(xIndex, yIndex), GetOnSurface(xIndex, yIndex));
        }

        internal bool HasAnyTileData(ushort xIndex, ushort yIndex)
        {
            return !Tiles[xIndex, yIndex].IsEmpty || !GetLower(xIndex, yIndex).IsEmpty ||
                   !GetOnSurface(xIndex, yIndex).IsEmpty || !GetRoof(xIndex, yIndex).IsEmpty;
        }

        internal bool TrySetTileLayer(ushort xIndex, ushort yIndex, TileLayer layer, TileLayerData data, out TileLayerData oldData)
        {
            if (xIndex >= ChunkSize)
                throw new ArgumentOutOfRangeException(nameof(xIndex), "Tile indices out of bounds.");

            if (yIndex >= ChunkSize)
                throw new ArgumentOutOfRangeException(nameof(yIndex), "Tile indices out of bounds.");

            if (layer == TileLayer.Surface)
            {
                var oldTile = Tiles[xIndex, yIndex];
                oldData = new TileLayerData(oldTile, _surfaceAlpha == null ? (byte)255 : _surfaceAlpha[xIndex, yIndex]);
                var changed = TrySetTile(xIndex, yIndex, data.ToTile(), out _, out _,
                    GetLower(xIndex, yIndex), GetOnSurface(xIndex, yIndex), GetRoof(xIndex, yIndex));
                // Sirius: store surface alpha separately (Tile has no alpha field).
                var newAlpha = data.IsEmpty ? (byte)255 : data.Alpha;
                if (_surfaceAlpha == null && newAlpha != 255)
                {
                    _surfaceAlpha = new byte[ChunkSize, ChunkSize];
                    // Default byte[,] is zero-filled; 0 would make all other surface tiles fully transparent.
                    for (ushort ax = 0; ax < ChunkSize; ax++)
                    for (ushort ay = 0; ay < ChunkSize; ay++)
                        _surfaceAlpha[ax, ay] = 255;
                }
                if (_surfaceAlpha != null)
                {
                    if (_surfaceAlpha[xIndex, yIndex] != newAlpha)
                    {
                        _surfaceAlpha[xIndex, yIndex] = newAlpha;
                        changed = true;
                    }
                    CompactSurfaceAlpha();
                }
                return changed;
            }

            var arr = GetLayerArray(layer);
            var oldHadAny = HasAnyTileData(xIndex, yIndex);
            if (arr == null)
            {
                oldData = TileLayerData.Empty;
                if (data.IsEmpty)
                    return false;

                arr = new TileLayerData[ChunkSize, ChunkSize];
                SetLayerArray(layer, arr);
                arr[xIndex, yIndex] = data;
                var newHadAny = HasAnyTileData(xIndex, yIndex);
                if (oldHadAny != newHadAny)
                    FilledTiles += newHadAny ? 1 : -1;
                DebugTools.Assert(FilledTiles >= 0);
                return true;
            }

            oldData = arr[xIndex, yIndex];
            if (oldData == data)
                return false;

            arr[xIndex, yIndex] = data;
            CompactLayers();
            var nowHasAny = HasAnyTileData(xIndex, yIndex);
            if (oldHadAny != nowHasAny)
                FilledTiles += nowHasAny ? 1 : -1;
            DebugTools.Assert(FilledTiles >= 0);
            return true;
        }

        private void CompactSurfaceAlpha()
        {
            if (_surfaceAlpha == null)
                return;
            foreach (var a in _surfaceAlpha)
            {
                if (a != 255)
                    return;
            }
            _surfaceAlpha = null;
        }

        internal TileLayerData GetTileLayer(ushort xIndex, ushort yIndex, TileLayer layer)
        {
            if (xIndex >= ChunkSize)
                throw new ArgumentOutOfRangeException(nameof(xIndex), "Tile indices out of bounds.");

            if (yIndex >= ChunkSize)
                throw new ArgumentOutOfRangeException(nameof(yIndex), "Tile indices out of bounds.");

            if (layer == TileLayer.Surface)
                return new TileLayerData(Tiles[xIndex, yIndex], _surfaceAlpha == null ? (byte)255 : _surfaceAlpha[xIndex, yIndex]);

            var arr = GetLayerArray(layer);
            return arr == null ? TileLayerData.Empty : arr[xIndex, yIndex];
        }

        internal TileLayerData GetLower(ushort xIndex, ushort yIndex) => GetTileLayer(xIndex, yIndex, TileLayer.Lower);
        internal TileLayerData GetOnSurface(ushort xIndex, ushort yIndex) => GetTileLayer(xIndex, yIndex, TileLayer.OnSurface);
        internal TileLayerData GetRoof(ushort xIndex, ushort yIndex) => GetTileLayer(xIndex, yIndex, TileLayer.Roof);

        internal bool HasLayerData(TileLayer layer)
        {
            // Sirius: surface alpha lives in its own sparse array.
            return layer == TileLayer.Surface ? _surfaceAlpha != null : GetLayerArray(layer) != null;
        }

        // Sirius: used when applying authoritative chunk state over the network.
        internal bool SetSurfaceAlpha(ushort xIndex, ushort yIndex, byte alpha)
        {
            if (alpha == 255 && _surfaceAlpha == null)
                return false;

            if (_surfaceAlpha == null)
            {
                _surfaceAlpha = new byte[ChunkSize, ChunkSize];
                for (ushort ax = 0; ax < ChunkSize; ax++)
                for (ushort ay = 0; ay < ChunkSize; ay++)
                    _surfaceAlpha[ax, ay] = 255;
            }

            if (_surfaceAlpha[xIndex, yIndex] == alpha)
                return false;

            _surfaceAlpha[xIndex, yIndex] = alpha;
            CompactSurfaceAlpha();
            return true;
        }

        private TileLayerData[,]? GetLayerArray(TileLayer layer)
        {
            return layer switch
            {
                TileLayer.Lower => _lowerLayer,
                TileLayer.OnSurface => _onSurfaceLayer,
                TileLayer.Roof => _roofLayer,
                _ => null
            };
        }

        private ref TileLayerData GetLayerRef(TileLayer layer, ushort xIndex, ushort yIndex, bool create)
        {
            switch (layer)
            {
                case TileLayer.Lower:
                    _lowerLayer ??= create ? new TileLayerData[ChunkSize, ChunkSize] : _lowerLayer;
                    if (_lowerLayer == null)
                        return ref TileLayerDataEmptyRef();
                    return ref _lowerLayer[xIndex, yIndex];
                case TileLayer.OnSurface:
                    _onSurfaceLayer ??= create ? new TileLayerData[ChunkSize, ChunkSize] : _onSurfaceLayer;
                    if (_onSurfaceLayer == null)
                        return ref TileLayerDataEmptyRef();
                    return ref _onSurfaceLayer[xIndex, yIndex];
                case TileLayer.Roof:
                    _roofLayer ??= create ? new TileLayerData[ChunkSize, ChunkSize] : _roofLayer;
                    if (_roofLayer == null)
                        return ref TileLayerDataEmptyRef();
                    return ref _roofLayer[xIndex, yIndex];
                default:
                    throw new ArgumentOutOfRangeException(nameof(layer), layer, "Unknown tile layer.");
            }
        }

        private static TileLayerData _emptyLayerData = TileLayerData.Empty;
        private static ref TileLayerData TileLayerDataEmptyRef() => ref _emptyLayerData;

        private bool TrySetLayerDataInternal(ushort xIndex, ushort yIndex, TileLayerData lower, TileLayerData onSurface, TileLayerData roof)
        {
            var changed = false;
            changed |= SetLayerValue(TileLayer.Lower, xIndex, yIndex, lower);
            changed |= SetLayerValue(TileLayer.OnSurface, xIndex, yIndex, onSurface);
            changed |= SetLayerValue(TileLayer.Roof, xIndex, yIndex, roof);
            CompactLayers();
            return changed;
        }

        private bool SetLayerValue(TileLayer layer, ushort xIndex, ushort yIndex, TileLayerData value)
        {
            var arr = GetLayerArray(layer);
            if (arr == null)
            {
                if (value.IsEmpty)
                    return false;

                arr = new TileLayerData[ChunkSize, ChunkSize];
                SetLayerArray(layer, arr);
                arr[xIndex, yIndex] = value;
                return true;
            }

            if (arr[xIndex, yIndex] == value)
                return false;

            arr[xIndex, yIndex] = value;
            return true;
        }

        private void SetLayerArray(TileLayer layer, TileLayerData[,]? value)
        {
            switch (layer)
            {
                case TileLayer.Lower:
                    _lowerLayer = value;
                    break;
                case TileLayer.OnSurface:
                    _onSurfaceLayer = value;
                    break;
                case TileLayer.Roof:
                    _roofLayer = value;
                    break;
            }
        }

        private void CompactLayers()
        {
            CompactLayer(TileLayer.Lower);
            CompactLayer(TileLayer.OnSurface);
            CompactLayer(TileLayer.Roof);
        }

        private void CompactLayer(TileLayer layer)
        {
            var arr = GetLayerArray(layer);
            if (arr == null)
                return;

            foreach (var t in arr)
            {
                if (!t.IsEmpty)
                    return;
            }

            SetLayerArray(layer, null);
        }

        [Conditional("DEBUG")]
        public void ValidateChunk()
        {
            var totalFilled = 0;
            for (ushort x = 0; x < ChunkSize; x++)
            {
                for (ushort y = 0; y < ChunkSize; y++)
                {
                    if (!GetCollisionTileData(x, y).IsEmpty)
                        totalFilled += 1;
                }
            }
            DebugTools.Assert(totalFilled == FilledTiles);
        }
    }

    /// <summary>
    /// Event delegate for <see cref="MapChunk.TileModified"/>.
    /// </summary>
    /// <param name="mapChunk">Chunk that the tile was on.</param>
    /// <param name="tileIndices">hunk Indices of the tile that was modified.</param>
    /// <param name="newTile">New version of the tile.</param>
    /// <param name="oldTile">Old version of the tile.</param>
    /// <param name="chunkShapeChanged">If changing this tile changed the shape of the chunk.</param>
    internal delegate void TileModifiedDelegate(EntityUid uid, MapGridComponent grid, MapChunk mapChunk, Vector2i tileIndices, Tile newTile, Tile oldTile, bool chunkShapeChanged);
}
