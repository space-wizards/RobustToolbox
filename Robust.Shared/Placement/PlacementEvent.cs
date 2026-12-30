using System.Collections.Generic;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Network;

namespace Robust.Shared.Placement;

public readonly record struct PlacementEntityChange(EntityUid Entity, EntityCoordinates Coordinates);

public sealed class PlacementEntityEvent : EntityEventArgs
{
    public readonly IReadOnlyList<PlacementEntityChange> Entities;

    public readonly PlacementEventAction PlacementEventAction;

    public readonly NetUserId? PlacerNetUserId;

    public PlacementEntityEvent(IReadOnlyList<PlacementEntityChange> entities, PlacementEventAction placementEventAction, NetUserId? placerNetUserId)
    {
        Entities = entities;
        PlacementEventAction = placementEventAction;
        PlacerNetUserId = placerNetUserId;
    }
}

public readonly record struct PlacementGridTiles(EntityUid Grid, bool CreatedGrid, IReadOnlyList<Vector2i> Indices);

public sealed class PlacementTileEvent : EntityEventArgs
{
    public readonly Tile Tile;

    public readonly IReadOnlyList<PlacementGridTiles> Grids;

    public readonly NetUserId? PlacerNetUserId;

    public PlacementTileEvent(Tile tile, IReadOnlyList<PlacementGridTiles> grids, NetUserId? placerNetUserId)
    {
        Tile = tile;
        Grids = grids;
        PlacerNetUserId = placerNetUserId;
    }
}

public enum PlacementEventAction
{
    Erase,
    Create,
}
