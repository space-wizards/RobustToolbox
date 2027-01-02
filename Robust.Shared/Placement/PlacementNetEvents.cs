using System;
using System.Collections.Generic;
using System.Numerics;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Serialization;

namespace Robust.Shared.Placement;

[Serializable, NetSerializable]
public sealed class PlacementStartEvent : EntityEventArgs
{
    public int Range;
    public bool IsTile;

    public string ObjType = string.Empty;

    public string AlignOption = string.Empty;
}

[Serializable, NetSerializable]
public sealed class PlacementCancelEvent : EntityEventArgs;

[Serializable, NetSerializable]
public sealed class RequestPlaceEntitiesEvent : EntityEventArgs
{
    public string Prototype = string.Empty;

    public Direction Direction;

    public bool Replacement;

    public List<NetCoordinates> Coordinates = new();

    public byte TileLayer { get; set; } = 1;
    public byte TileAlpha { get; set; } = 255;
}

[Serializable, NetSerializable]
public sealed class RequestPlaceTilesEvent : EntityEventArgs
{
    public int TileType;

    public Direction Direction;

    /// <summary>
    /// Used to determine tile sprite mirroring.
    /// </summary>
    public bool Mirrored;

    public bool CreateGrid;

    public bool ContinueDrag;

    public List<NetCoordinates> Coordinates = new();

    public byte TileLayer { get; set; } = 1;
    public byte TileAlpha { get; set; } = 255;
}

[Serializable, NetSerializable]
public sealed class RequestEraseEntityEvent : EntityEventArgs
{
    public NetEntity Entity;
}

[Serializable, NetSerializable]
public sealed class RequestEraseRectEvent : EntityEventArgs
{
    public NetCoordinates Center;
    public Vector2 Size;
    public Angle Rotation;
}
