using System;

namespace Robust.Shared.Map;

/// <summary>
///     Sirius: logical tile layers placed on the same grid cell.
///     Surface is the legacy/default tile stored in <see cref="Tile"/>.
/// </summary>
[Serializable]
public enum TileLayer : byte
{
    Lower = 0,
    Surface = 1,
    OnSurface = 2,
    Roof = 3,
}

public static class TileLayerHelpers
{
    public const int LayerCount = 4;

    public static bool IsValid(this TileLayer layer)
    {
        return (byte) layer < LayerCount;
    }
}
