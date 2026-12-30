using System.Collections.Frozen;
using Robust.Shared.IoC;
using Robust.Shared.Localization;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.Manager.Attributes;

namespace Robust.Shared.ColorNaming;

/// <summary>
/// A prototype for storing arbitrary, named references to colors.
/// </summary>
/// <remarks>
/// Live updating an existing palette will NOT update existing references to paletted colors!
/// This means that entities (etc.) will still use the old values from the palette before the update.
/// </remarks>
[Prototype(loadPriority: 1000)]
public sealed partial class PalettePrototype : IPrototype, ISerializationHooks
{
    [IdDataField]
    public string ID { get; private set; } = null!;

    /// <summary>
    /// A localizable name for the palette.
    /// </summary>
    [DataField(required: true)]
    public LocId Name { get; private set; } = null!;

    /// <summary>
    /// A dictionary of names to colors.
    /// </summary>
    /// <remarks>
    /// When being defined in YAML, colors should not be stored as references to other palettes.
    /// System colors (e.g. <see cref="Color.DarkRed"/>) can be used.
    /// </remarks>
    [DataField(required: true)]
    public FrozenDictionary<string, Color> Colors { get; private set; } = null!;

    /// <summary>
    /// Post-deserialize callback, adds the named colors into the palette manager.
    /// </summary>
    void ISerializationHooks.AfterDeserialization()
    {
        var paletteMan = IoCManager.Resolve<IPaletteManagerInternal>();
        paletteMan.Add(this);
    }
}
