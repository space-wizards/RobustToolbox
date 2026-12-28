using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using JetBrains.Annotations;
using Robust.Shared.IoC;
using Robust.Shared.Log;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Robust.Shared.ColorNaming;

/// <summary>
/// A manager for palettes. Allows mapping named colors to known, fixed values.
/// </summary>
public sealed partial class PaletteManager : IPaletteManagerInternal
{
    [Dependency] private IPrototypeManager _protoMan = default!;
    [Dependency] private ILogManager _logs = default!;

    private ISawmill _sawmill = default!;

    // This should be a FrozenDictionary, but you'd need to freeze the dictionary after reading (only) the PalettePrototypes.
    private readonly Dictionary<string, Color> _colorsByQualifiedName;
    private readonly Dictionary<ProtoId<PalettePrototype>, IReadOnlyList<Color>> _colorsByPalette;

    // If true, the _colors* dictionaries shouldn't be changed - they'll be changed on prototype reload.
    // FIXME: references to new color names added/changed values in prototype changes will fail.
    private bool _isFrozen;

    /// <inheritdoc cref="PaletteManager"/>
    public PaletteManager()
    {
        _colorsByPalette = new();
        _colorsByQualifiedName = new();
    }

    [PublicAPI]
    public void Initialize()
    {
        _isFrozen = true;

        _sawmill = _logs.GetSawmill("palette");

        

        _protoMan.PrototypesReloaded += OnPrototypesReloaded;
    }

    [PublicAPI]
    public Color GetQualifiedColor(string name)
    {
        return _colorsByQualifiedName[name];
    }

    [PublicAPI]
    public bool TryGetQualifiedColor(string name, [NotNullWhen(true)] out Color? color)
    {
        if (!_colorsByQualifiedName.TryGetValue(name, out var namedColor))
        {
            color = null;
            return false;
        }

        color = namedColor;
        return true;
    }

    [PublicAPI]
    public IReadOnlyList<Color> GetPaletteColors(ProtoId<PalettePrototype> palette)
    {
        return _colorsByPalette[palette];
    }

    [PublicAPI]
    public bool TryGetPaletteColors(ProtoId<PalettePrototype> palette, [NotNullWhen(true)] out IReadOnlyList<Color>? colors)
    {
        if (!_colorsByPalette.TryGetValue(palette, out var paletteColors))
        {
            colors = null;
            return false;
        }

        colors = paletteColors;
        return true;
    }

    public void Add(PalettePrototype proto)
    {
        // After being initialized, we'll catch this on the prototype reload, but it is fine -
        // we will have OnPrototypesReloaded handling it properly.
        if (_isFrozen)
        {
            _sawmill.Warning(
                $"Attempted to update PaletteManager stored data by adding {proto.ID} after initialization! "
                + $"If you see this message as a result of 'loadprototype' command - this does not indicate failure."
            );
            return;
        }

        _colorsByPalette.Add(proto.ID, ImmutableArray.CreateRange(proto.Colors.Values));
        foreach (var (name, color) in proto.Colors)
        {
            _colorsByQualifiedName.Add(proto.ID + "." + name, color);
        }
    }

    /// <summary>
    /// Prototype reload handler, refreshes the palette manager's references to palette colours.
    /// </summary>
    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (!args.WasModified<PalettePrototype>())
            return;

        var count = _protoMan.Count<PalettePrototype>();

        _colorsByQualifiedName.Clear();
        _colorsByPalette.Clear();
        _colorsByQualifiedName.EnsureCapacity(count);
        _colorsByPalette.EnsureCapacity(count);

        foreach (var palette in _protoMan.EnumeratePrototypes<PalettePrototype>())
        {
            List<Color> paletteColors = new(palette.Colors.Count);
            foreach (var color in palette.Colors)
            {
                paletteColors.Add(color.Value);
                _colorsByQualifiedName.Add(palette.ID + "." + color.Key, color.Value);
            }
            _colorsByPalette[palette.ID] = ImmutableArray.CreateRange(paletteColors);
        }
    }
}
