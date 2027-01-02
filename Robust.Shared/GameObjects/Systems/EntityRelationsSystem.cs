using System.Collections.Generic;
using Robust.Shared.IoC;
using Robust.Shared.Network;

namespace Robust.Shared.GameObjects;

/// <summary>
/// A system that manually handles <see cref="EntityRelationsComponent"/>'s entity relation events,
/// since it can't modify itself without copying the set.
/// </summary>
public sealed partial class EntityRelationsSystem : EntitySystem
{
    // TODO Relations
    // Consider allowing client-only relations.
    // Currently the client just ignores this whole system.
    [Dependency] private INetManager _net = default!;

    [Dependency] private EntityQuery<EntityRelationsComponent> _relationsQuery;

    public override void Initialize()
    {
        EntityManager.ComponentAdded += args =>
        {
            if (args.BaseArgs.Component is not IRelationsComponent comp)
                return;

            comp.StartupRelations(args.BaseArgs.Owner, this, EntityManager);
        };

        EntityManager.ComponentRemoved += args =>
        {
            if (args.BaseArgs.Component is not IRelationsComponent comp)
                return;

            comp.ShutdownRelations(args.BaseArgs.Owner, this, EntityManager, args.Terminating);
        };
    }

    /// <summary>
    /// An array cache needed to iterate through <see cref="ICollection{T}"/>s without allocating.
    /// </summary>
    private EntityUid[] _uidCache = new EntityUid[16];

    [SubscribeLocalEvent]
    private static void OnEntityRelationDelete(Entity<EntityRelationsComponent> ent, ref EntityRelationDeleteEvent args)
    {
        ent.Comp.Relations.Remove(args.Relation);
    }

    [SubscribeLocalEvent]
    private void OnEntityRelationDelete(Entity<EntityRelationsComponent> ent, ref ComponentShutdown args)
    {
        ClearRelations(ent.AsNullable());
    }
}

/// <summary>
/// Raised by an entity on each of its relations, so the subscribers can clear the relation
/// to prevent storing a reference to an invalid EntityUid.
/// </summary>
/// <param name="Relation">
/// A relation that is about to become invalid.
/// After the event is handled, it has to be removed from all fields of the handler component.
/// </param>
[ByRefEvent]
public readonly record struct EntityRelationDeleteEvent(EntityUid Relation);

/// <summary>
/// An event that is raised on the entity owning an <see cref="EntityRelationsComponent"/> that is currently shutting down.
/// Sets all relation fields in the component to null.
/// This is raised if the owning entity isn't terminating and the component itself was removed explicitly.
/// </summary>
[ByRefEvent]
public readonly record struct EntityRelationShutdownEvent;
