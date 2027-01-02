using System;
using System.Collections.Generic;
using System.Numerics;
using Robust.Server.GameObjects;
using Robust.Shared.Enums;
using Robust.Shared.Analyzers;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Network;
using Robust.Shared.Placement;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Robust.Server.Placement;

public sealed partial class PlacementSystem : SharedPlacementSystem
{
    [Dependency] private ITileDefinitionManager _tileDefinitionManager = default!;
    [Dependency] private ISharedPlayerManager _player = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private SharedTransformSystem _xformSystem = default!;

    [Dependency] private EntityQuery<ActorComponent> _actorQuery;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery;

    private readonly Dictionary<NetUserId, EntityUid> _dragGrids = new();

    //TO-DO: Expand for multiple permission per mob?
    //       Add support for multi-use placeables (tiles etc.).
    //Holds build permissions for all mobs. A list of mobs and the objects they're allowed to request and how. One permission per mob.
    public List<PlacementInformation> BuildPermissions { get; set; } = new();

    public override void Initialize()
    {
        base.Initialize();

        _player.PlayerStatusChanged += OnPlayerStatusChanged;
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _player.PlayerStatusChanged -= OnPlayerStatusChanged;
    }

    private void OnPlayerStatusChanged(object? sender, SessionStatusEventArgs args)
    {
        if (args.NewStatus == SessionStatus.Disconnected)
            _dragGrids.Remove(args.Session.UserId);
    }

    [SubscribeNetworkEvent]
    private void OnPlaceTiles(RequestPlaceTilesEvent msg, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;

        if (!CanRequest(session, PlacementRequestType.PlaceTiles))
            return;

        // Don't have an entity, don't get to place.
        if (session.AttachedEntity == null)
            return;

        if (!_tileDefinitionManager.TryGetDefinition(msg.TileType, out var tileDef))
        {
            Log.Warning($"{session} tried to place unknown tile {msg.TileType}");
            return;
        }

        var coordinates = GetValidCoordinates(session, tileDef.ID, msg.Coordinates);

        if (coordinates.Count == 0)
            return;

        var tile = GetPlacementTile(tileDef, msg.Direction, msg.Mirrored);
        // Sirius
        var tileLayer = (TileLayer) Math.Clamp((int) msg.TileLayer, 0, (int) TileLayer.Roof);
        var tileAlpha = msg.TileAlpha;

        EntityUid? dragGrid = null;
        if (msg.ContinueDrag && _dragGrids.TryGetValue(session.UserId, out var existing) && !TerminatingOrDeleted(existing))
            dragGrid = existing;
        else
            _dragGrids.Remove(session.UserId);

        var changes = PlaceTiles(tile, coordinates, msg.CreateGrid, session.UserId, dragGrid, tileLayer, tileAlpha);

        foreach (var change in changes)
        {
            if (change.CreatedGrid)
            {
                _dragGrids[session.UserId] = change.Grid;
                break;
            }
        }
    }

    public IReadOnlyList<PlacementGridTiles> PlaceTiles(
        Tile tile,
        IReadOnlyList<EntityCoordinates> coordinates,
        bool createGrid,
        NetUserId? placer = null,
        EntityUid? offGridTarget = null,
        TileLayer tileLayer = TileLayer.Surface,
        byte tileAlpha = 255)
    {
        MapGridComponent? targetGrid = null;
        var targetMap = MapId.Nullspace;

        if (offGridTarget is { } target && _gridQuery.TryComp(target, out targetGrid))
            targetMap = Transform(target).MapID;
        else
            offGridTarget = null;

        var onGrid = new Dictionary<EntityUid, HashSet<Vector2i>>();
        var offGrid = new Dictionary<MapId, List<Vector2>>();

        foreach (var coords in coordinates)
        {
            if (!coords.IsValid(EntityManager))
                continue;

            var gridUid = coords.EntityId;

            if (_gridQuery.TryComp(gridUid, out var grid) ||
                _maps.TryFindGridAt(_xformSystem.ToMapCoordinates(coords), out gridUid, out grid))
            {
                if (!onGrid.TryGetValue(gridUid, out var indices))
                    onGrid[gridUid] = indices = new HashSet<Vector2i>();

                indices.Add(_maps.CoordinatesToTile(gridUid, grid, coords));
            }
            else if (createGrid && !tile.IsEmpty)
            {
                var mapCoords = _xformSystem.ToMapCoordinates(coords);

                if (offGridTarget is { } targetUid && mapCoords.MapId == targetMap)
                {
                    if (!onGrid.TryGetValue(targetUid, out var targetIndices))
                        onGrid[targetUid] = targetIndices = new HashSet<Vector2i>();

                    targetIndices.Add(_maps.WorldToTile(targetUid, targetGrid!, mapCoords.Position));
                    continue;
                }

                if (!offGrid.TryGetValue(mapCoords.MapId, out var positions))
                    offGrid[mapCoords.MapId] = positions = new List<Vector2>();

                positions.Add(mapCoords.Position);
            }
        }

        if (onGrid.Count == 0 && offGrid.Count == 0)
            return [];

        var changes = new List<PlacementGridTiles>(onGrid.Count + offGrid.Count);
        var tiles = new List<(Vector2i, Tile)>();

        foreach (var (gridUid, indices) in onGrid)
        {
            changes.Add(SetGridTiles((gridUid, _gridQuery.Comp(gridUid)), indices, tile, tiles, false, tileLayer, tileAlpha));
        }

        foreach (var (mapId, positions) in offGrid)
        {
            var newGrid = _maps.CreateGridEntity(mapId);

            _xformSystem.SetWorldPosition(newGrid.Owner, positions[0] - newGrid.Comp.TileSizeHalfVector);

            var indices = new HashSet<Vector2i>(positions.Count);

            foreach (var pos in positions)
            {
                indices.Add(_maps.WorldToTile(newGrid.Owner, newGrid.Comp, pos));
            }

            changes.Add(SetGridTiles(newGrid, indices, tile, tiles, true, tileLayer, tileAlpha));
        }

        RaiseLocalEvent(new PlacementTileEvent(tile, changes, placer));
        return changes;
    }

    private PlacementGridTiles SetGridTiles(
        Entity<MapGridComponent> grid,
        HashSet<Vector2i> indices,
        Tile tile,
        List<(Vector2i, Tile)> tiles,
        bool createdGrid,
        TileLayer layer = TileLayer.Surface,
        byte alpha = 255)
    {
        // Sirius: per-layer/alpha placement.
        if (layer == TileLayer.Surface && alpha == 255)
        {
            tiles.Clear();

            foreach (var index in indices)
            {
                tiles.Add((index, tile));
            }

            _maps.SetTiles(grid, tiles);
            return new PlacementGridTiles(grid.Owner, createdGrid, [..indices]);
        }

        var data = tile.TypeId == 0
            ? TileLayerData.Empty
            : new TileLayerData(tile.TypeId, 0, 0, (byte)tile.RotationMirroring, alpha);
        foreach (var index in indices)
        {
            _maps.SetTileLayer(grid.Owner, grid.Comp, index, layer, data);
        }

        return new PlacementGridTiles(grid.Owner, createdGrid, [..indices]);
    }

    /// <summary>
    /// Deletes any existing entity.
    /// </summary>
    [SubscribeNetworkEvent]
    private void OnEraseEntity(RequestEraseEntityEvent msg, EntitySessionEventArgs args)
    {
        if (!CanRequest(args.SenderSession, PlacementRequestType.EraseEntity))
            return;

        var entity = GetEntity(msg.Entity);

        if (!Exists(entity))
            return;

        EraseEntities([new PlacementEntityChange(entity, Transform(entity).Coordinates)], args.SenderSession);
    }

    /// <summary>
    /// Deletes almost any existing entity within a selection box.
    /// </summary>
    [SubscribeNetworkEvent]
    private void OnEraseRect(RequestEraseRectEvent msg, EntitySessionEventArgs args)
    {
        if (!CanRequest(args.SenderSession, PlacementRequestType.EraseRect))
            return;

        var centerCoords = _xformSystem.ToMapCoordinates(msg.Center);
        var centerPos = centerCoords.Position;

        var box = Box2.CenteredAround(centerPos, msg.Size);
        var boxRotated = new Box2Rotated(box, msg.Rotation, centerPos);
        var erased = new List<PlacementEntityChange>();

        foreach (var entity in _lookup.GetEntitiesIntersecting(centerCoords.MapId, boxRotated))
        {
            if (TerminatingOrDeleted(entity)
                || _gridQuery.HasComp(entity)
                || _actorQuery.HasComp(entity)
                || IsChildOfActor(entity))
            {
                continue;
            }

            erased.Add(new PlacementEntityChange(entity, Transform(entity).Coordinates));
        }

        EraseEntities(erased, args.SenderSession);
    }

    private bool IsChildOfActor(EntityUid uid)
    {
        var parent = Transform(uid).ParentUid;

        while (parent.IsValid())
        {
            if (_actorQuery.HasComp(parent))
                return true;

            parent = Transform(parent).ParentUid;
        }

        return false;
    }

    /// <summary>
    ///  Places mob in entity placement mode with given settings.
    /// </summary>
    public void SendPlacementBegin(EntityUid mob, int range, string objectType, string alignOption)
    {
        SendPlacementStart(mob, range, false, objectType, alignOption);
    }

    /// <summary>
    ///  Places mob in tile placement mode with given settings.
    /// </summary>
    public void SendPlacementBeginTile(EntityUid mob, int range, string tileType, string alignOption)
    {
        SendPlacementStart(mob, range, true, tileType, alignOption);
    }

    private void SendPlacementStart(EntityUid mob, int range, bool isTile, string objType, string alignOption)
    {
        if (!_actorQuery.TryComp(mob, out var actor))
            return;

        RaiseNetworkEvent(new PlacementStartEvent
            {
                Range = range,
                IsTile = isTile,
                ObjType = objType,
                AlignOption = alignOption,
            },
            actor.PlayerSession);
    }

    /// <summary>
    ///  Cancels object placement mode for given mob.
    /// </summary>
    public void SendPlacementCancel(EntityUid mob)
    {
        if (!_actorQuery.TryComp(mob, out var actor))
            return;

        RaiseNetworkEvent(new PlacementCancelEvent(), actor.PlayerSession);
    }

    /// <summary>
    ///  Gives Mob permission to place entity and places it in object placement mode.
    /// </summary>
    public void StartBuilding(EntityUid mob, int range, string objectType, string alignOption)
    {
        AssignBuildPermission(mob, range, objectType, alignOption);
        SendPlacementBegin(mob, range, objectType, alignOption);
    }

    /// <summary>
    ///  Gives Mob permission to place tile and places it in object placement mode.
    /// </summary>
    public void StartBuildingTile(EntityUid mob, int range, string tileType, string alignOption)
    {
        AssignBuildPermissionTile(mob, range, tileType, alignOption);
        SendPlacementBeginTile(mob, range, tileType, alignOption);
    }

    /// <summary>
    ///  Revokes open placement Permission and cancels object placement mode.
    /// </summary>
    public void CancelBuilding(EntityUid mob)
    {
        RevokeAllBuildPermissions(mob);
        SendPlacementCancel(mob);
    }

    /// <summary>
    ///  Gives a mob a permission to place a given Entity.
    /// </summary>
    public void AssignBuildPermission(EntityUid mob, int range, string objectType, string alignOption)
    {
        // Already has one? Revoke the old one and add this one.
        RevokeAllBuildPermissions(mob);
        BuildPermissions.Add(new PlacementInformation
        {
            MobUid = mob,
            Range = range,
            IsTile = false,
            EntityType = objectType,
            PlacementOption = alignOption
        });
    }

    /// <summary>
    ///  Gives a mob a permission to place a given Tile.
    /// </summary>
    public void AssignBuildPermissionTile(EntityUid mob, int range, string tileType, string alignOption)
    {
        // Already has one? Revoke the old one and add this one.
        RevokeAllBuildPermissions(mob);
        BuildPermissions.Add(new PlacementInformation
        {
            MobUid = mob,
            Range = range,
            IsTile = true,
            TileType = _tileDefinitionManager[tileType].TileId,
            PlacementOption = alignOption
        });
    }

    /// <summary>
    ///  Removes all building Permissions for given mob.
    /// </summary>
    public void RevokeAllBuildPermissions(EntityUid mob)
    {
        BuildPermissions.RemoveAll(permission => permission.MobUid == mob);
    }
}
