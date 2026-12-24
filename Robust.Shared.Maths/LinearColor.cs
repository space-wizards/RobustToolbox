using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using JetBrains.Annotations;

namespace Robust.Shared.Maths;

/// <summary>
/// A color in linear light where twice the value is twice the light. Used for lighting and blending math.
/// Values can go above 1.
/// </summary>
/// <remarks>
/// Use <see cref="Color"/> for anything picked, stored, or networked. That one is sRGB.
/// Converting between them is always explicit, see <see cref="Color.ToLinear"/> and <see cref="ToSrgb"/>.
/// </remarks>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct LinearColor(float R, float G, float B, float A = 1f)
{
    public static readonly LinearColor Black = new(0f, 0f, 0f);
    public static readonly LinearColor White = new(1f, 1f, 1f);

    /// <summary>
    /// Vector representation.
    /// </summary>
    public Vector4 RGBA => Unsafe.BitCast<LinearColor, Vector4>(this);

    public LinearColor(Vector4 rgba) : this(rgba.X, rgba.Y, rgba.Z, rgba.W)
    {
    }

    /// <summary>
    /// Converts this color to sRGB.
    /// </summary>
    [Pure]
    public Color ToSrgb()
    {
        return Color.ToSrgb(new Color(R, G, B, A));
    }
}
