namespace Robust.Client.Graphics;

/// <summary>
///     Which side of a triangle is skipped when drawing.
///     The front side has its vertices going counterclockwise on screen, mirroring a shape swaps the sides.
/// </summary>
public enum CullMode : byte
{
    /// <summary>
    ///     Draw both sides.
    /// </summary>
    None,

    /// <summary>
    ///     Skip triangles facing away from the viewer.
    /// </summary>
    Back,

    /// <summary>
    ///     Skip triangles facing the viewer.
    /// </summary>
    Front,
}
