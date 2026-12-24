using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.Maths;
using Robust.Shared.Serialization.Manager.Attributes;
using Robust.Shared.ViewVariables;

namespace Robust.Shared.Map.Components;

/// <summary>
/// Controls per-map lighting values.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class MapLightComponent : Component
{
    public static readonly Color DefaultColor = Color.Black;

    /// <summary>
    /// Ambient light, in sRGB like any other color.
    /// </summary>
    [DataField]
    public Color AmbientLightColor = DefaultColor;
}
