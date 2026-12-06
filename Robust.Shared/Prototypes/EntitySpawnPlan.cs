using Robust.Shared.GameObjects;
using Robust.Shared.Serialization;

namespace Robust.Shared.Prototypes;

/// <summary>
/// Data needed to spawn a specific <see cref="EntityPrototype"/>.
/// </summary>
internal sealed class EntitySpawnPlan
{
    /// <summary>
    /// The registry this plan was built from.
    /// </summary>
    public readonly ComponentRegistry Source;

    /// <summary>
    /// Component names in the same order as the prototype's components.
    /// </summary>
    public readonly string[] Names;

    public readonly ComponentRegistration[] Registrations;

    /// <summary>
    /// The prototype's data for each component in the same order as the prototype's components.
    /// </summary>
    public readonly IComponent[] Data;

    /// <summary>
    /// Serialization methods for each component.
    /// </summary>
    public readonly ISerializationGenerated?[] Generated;

    public readonly bool[] NoNetSync;

    /// <summary>
    /// The archetype changes when spawning this prototype on a new entity.
    /// </summary>
    public int[]? ArchetypeFrom;

    /// <inheritdoc cref="ArchetypeFrom"/>
    public int[]? ArchetypeTo;

    public EntitySpawnPlan(ComponentRegistry source, IComponentFactory factory)
    {
        Source = source;
        var count = source.Count;
        Names = new string[count];
        Registrations = new ComponentRegistration[count];
        Data = new IComponent[count];
        Generated = new ISerializationGenerated?[count];
        NoNetSync = new bool[count];

        var i = 0;
        foreach (var (name, entry) in source)
        {
            Names[i] = name;
            Registrations[i] = factory.GetRegistration(name);
            Data[i] = entry.Component;
            if (entry.Component is ISerializationGenerated generated && entry.Component.GetType() == Registrations[i].Type)
                Generated[i] = generated;
            NoNetSync[i] = !entry.Component.NetSyncEnabled;
            i++;
        }
    }
}
