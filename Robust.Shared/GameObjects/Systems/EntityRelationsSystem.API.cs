using System;
using System.Collections.Generic;
using JetBrains.Annotations;
using Robust.Shared.Collections;
using Robust.Shared.Utility;

namespace Robust.Shared.GameObjects;

public sealed partial class EntityRelationsSystem
{
    /// <summary>
    /// Assign an entity to have a relation. Clears the passed relation if it's not null.
    /// </summary>
    /// <param name="owner">Owner of the provided <see cref="relation"/> that has a component that stores the reference.</param>
    /// <param name="relation">The relation struct that will hold the reference to <see cref="entity"/>.</param>
    /// <param name="entity">An entity that will become related to <see cref="owner"/> and stored in the <see cref="relation"/>.</param>
    [PublicAPI]
    public void SetRelation(
        Entity<EntityRelationsComponent?> owner,
        ref EntityUid? relation,
        Entity<EntityRelationsComponent?>? entity)
    {
        if (_net.IsClient)
            return;

        DebugTools.Assert(owner.Owner != entity,
            $"Entity {ToPrettyString(owner.Owner)} attempted to set an Entity Relation to itself!");

        if (!entity.HasValue)
        {
            if (relation != null)
                ClearRelation(owner, ref relation);

            relation = null;
            return;
        }

        var ent = entity.Value;

        // TODO add EnsureComp methods to EntityQuery
        if (!_relationsQuery.Resolve(ent.Owner, ref ent.Comp, false))
            EnsureComp(ref ent);

        if (!_relationsQuery.Resolve(owner.Owner, ref owner.Comp, false))
            EnsureComp(ref owner);

        if (relation != null)
            ClearRelation(owner, ref relation);

        relation = entity;
        ent.Comp!.Relations.Add(owner);
        owner.Comp!.Relations.Add(relation.Value);
    }

    /// <summary>
    /// Assign an entity to have a relation. Clears the passed relation if it's not null.
    /// </summary>
    /// <param name="owner">Owner of the provided <see cref="relation"/> that has a component that stores the reference.</param>
    /// <param name="relation">The relation struct that will hold the reference to <see cref="entity"/>.</param>
    /// <param name="entity">An entity that will become related to <see cref="owner"/> and stored in the <see cref="relation"/>.</param>
    [PublicAPI]
    public void SetRelation(
        Entity<EntityRelationsComponent?> owner,
        [System.Diagnostics.CodeAnalysis.NotNull]
        ref EntityUid? relation,
        Entity<EntityRelationsComponent?> entity)
    {
        if (_net.IsClient)
        {
            relation = entity;
            return;
        }

        DebugTools.Assert(owner.Owner != entity.Owner,
            $"Entity {ToPrettyString(owner.Owner)} attempted to set an Entity Relation to itself!");

        // TODO add EnsureComp methods to EntityQuery
        if (!_relationsQuery.Resolve(entity.Owner, ref entity.Comp, false))
            EnsureComp(ref entity);

        if (!_relationsQuery.Resolve(owner.Owner, ref owner.Comp, false))
            EnsureComp(ref owner);

        if (relation != null)
            ClearRelation(owner, ref relation);

        relation = entity;
        entity.Comp!.Relations.Add(owner);
        owner.Comp!.Relations.Add(relation.Value);
    }

    /// <summary>
    /// Sets a relation between the <see cref="entity"/> and the <see cref="owner"/>
    /// and adds the entity to a collection of <see cref="relations"/>.
    /// </summary>
    /// <param name="owner">Owner of a collection of relations.</param>
    /// <param name="relations">A collection of relations to store the result in.</param>
    /// <param name="entity">An entity that will become related to <see cref="owner"/> and stored in <see cref="relations"/>.</param>
    [PublicAPI]
    public void AddRelation(
        Entity<EntityRelationsComponent?> owner,
        ICollection<EntityUid> relations,
        Entity<EntityRelationsComponent?>? entity)
    {
        if (_net.IsClient)
            return;

        if (entity == null)
            return;

        EntityUid? copy = null;
        SetRelation(owner, ref copy, entity.Value);
        relations.Add(copy.Value);
    }

    /// <summary>
    /// Sets a relation between the <see cref="entity"/> and the <see cref="owner"/>
    /// and adds the entity to a dictionary of <see cref="relations"/> together with a <see cref="value"/>.
    /// </summary>
    /// <param name="owner">Owner of all provided relations.</param>
    /// <param name="relations">A set of relations to store the result in.</param>
    /// <param name="entity">An entity that will become related to <see cref="owner"/> and stored in <see cref="relations"/>.</param>
    /// <param name="value">The value to add paired with the new relation.</param>
    [PublicAPI]
    public void AddRelation<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<EntityUid, T> relations,
        Entity<EntityRelationsComponent?>? entity,
        T value)
    {
        if (_net.IsClient)
            return;

        if (entity == null)
            return;

        EntityUid? copy = null;
        SetRelation(owner, ref copy, entity.Value);
        relations.Add(copy.Value, value);
    }

    /// <summary>
    /// Sets a relation between the <see cref="entity"/> and the <see cref="owner"/>
    /// and adds the entity to a dictionary of <see cref="relations"/> together with a <see cref="key"/>.
    /// </summary>
    /// <param name="owner">Owner of all provided relations.</param>
    /// <param name="relations">A set of relations to store the result in.</param>
    /// <param name="entity">An entity that will become related to <see cref="owner"/> and stored in <see cref="relations"/>.</param>
    /// <param name="key">The key to add paired with the new relation.</param>
    [PublicAPI]
    public void AddRelation<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<T, EntityUid> relations,
        Entity<EntityRelationsComponent?>? entity,
        T key) where T : notnull
    {
        if (_net.IsClient)
            return;

        if (entity == null)
            return;

        EntityUid? copy = null;
        SetRelation(owner, ref copy, entity.Value);
        relations.Add(key, copy.Value);
    }

    /// <summary>
    /// Sets a list of entities to have a relation with an <see cref="owner"/> entity.
    /// </summary>
    /// <param name="owner">Owner of all provided relations.</param>
    /// <param name="relations">A list of relations to store the result in.</param>
    /// <param name="entities">A list of entities to add to the relations list.</param>
    [PublicAPI]
    public void AddRelations(
        Entity<EntityRelationsComponent?> owner,
        ICollection<EntityUid> relations,
        ICollection<EntityUid> entities)
    {
        if (_net.IsClient)
            return;

        if (!_relationsQuery.Resolve(owner.Owner, ref owner.Comp, false))
            EnsureComp(ref owner);

        foreach (var entity in entities)
        {
            DebugTools.Assert(owner.Owner != entity,
                $"Entity {ToPrettyString(owner.Owner)} attempted to set an Entity Relation to itself!");

            EntityUid? relation = null;
            SetRelation(owner, ref relation, entity);
            relations.Add(relation.Value);
        }
    }

    /// <summary>
    /// Sets an array of entities to have a relation with an <see cref="owner"/> entity.
    /// </summary>
    /// <remarks>
    /// The overload exists as a 0-allocation alternative via using span params.
    /// </remarks>
    /// <param name="owner">Owner of all provided relations.</param>
    /// <param name="relations">A list of relations to store the result in.</param>
    /// <param name="entities">An array of entities to add to the relations list.</param>
    [PublicAPI]
    public void AddRelations(
        Entity<EntityRelationsComponent?> owner,
        ICollection<EntityUid> relations,
        params ReadOnlySpan<Entity<EntityRelationsComponent?>?> entities)
    {
        if (_net.IsClient)
            return;

        if (!_relationsQuery.Resolve(owner.Owner, ref owner.Comp, false))
            EnsureComp(ref owner);

        foreach (var entity in entities)
        {
            if (entity == null)
                continue;

            DebugTools.Assert(owner.Owner != entity,
                $"Entity {ToPrettyString(owner.Owner)} attempted to set an Entity Relation to itself!");

            EntityUid? relation = null;
            SetRelation(owner, ref relation, entity.Value);
            relations.Add(relation.Value);
        }
    }

    /// <summary>
    /// Sets a dictionary of entities as keys to have a relation with an <see cref="owner"/> entity.
    /// </summary>
    /// <param name="owner">Owner of all provided relations.</param>
    /// <param name="relations">A set of relations to store the result in.</param>
    /// <param name="entities">A set of entities to add to the relations set.</param>
    [PublicAPI]
    public void AddRelations<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<EntityUid, T> relations,
        Dictionary<EntityUid, T> entities)
    {
        if (_net.IsClient)
            return;

        if (!_relationsQuery.Resolve(owner.Owner, ref owner.Comp, false))
            EnsureComp(ref owner);

        foreach (var (entity, value) in entities)
        {
            DebugTools.Assert(owner.Owner != entity,
                $"Entity {ToPrettyString(owner.Owner)} attempted to set an Entity Relation to itself!");

            EntityUid? relation = null;
            SetRelation(owner, ref relation, entity);
            relations.Add(relation.Value, value);
        }
    }

    /// <summary>
    /// Sets a dictionary of entities as values to have a relation with an <see cref="owner"/> entity.
    /// </summary>
    /// <param name="owner">Owner of all provided relations.</param>
    /// <param name="relations">A set of relations to store the result in.</param>
    /// <param name="entities">A set of entities to add to the relations set.</param>
    [PublicAPI]
    public void AddRelations<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<T, EntityUid?> relations,
        Dictionary<T, EntityUid> entities) where T : notnull
    {
        if (_net.IsClient)
            return;

        if (!_relationsQuery.Resolve(owner.Owner, ref owner.Comp, false))
            EnsureComp(ref owner);

        foreach (var (key, entity) in entities)
        {
            DebugTools.Assert(owner.Owner != entity,
                $"Entity {ToPrettyString(owner.Owner)} attempted to set an Entity Relation to itself!");

            EntityUid? relation = null;
            SetRelation(owner, ref relation, entity);
            relations.Add(key, relation);
        }
    }

    /// <summary>
    /// Sets a list of entities to have a relation with an <see cref="owner"/> entity.
    /// </summary>
    /// <param name="owner">Owner of all provided relations.</param>
    /// <param name="relations">A list of relations to store the result in.</param>
    /// <param name="entities">A list of entities to add to the relations list.</param>
    [PublicAPI]
    public void SetRelations(
        Entity<EntityRelationsComponent?> owner,
        ICollection<EntityUid> relations,
        ICollection<EntityUid> entities)
    {
        if (_net.IsClient)
            return;

        Extensions.EnsureLength(ref _uidCache, relations.Count);
        relations.CopyTo(_uidCache, 0);
        foreach (var relation in _uidCache.AsSpan(0, relations.Count))
        {
            EntityUid? copy = relation;
            ClearRelation(owner, ref copy);
        }
        relations.Clear();

        Extensions.EnsureLength(ref _uidCache, entities.Count);
        entities.CopyTo(_uidCache, 0);
        foreach (var entity in _uidCache.AsSpan(0, entities.Count))
        {
            EntityUid? copy = null;
            SetRelation(owner, ref copy, entity);
            relations.Add(copy.Value);
        }
    }

    /// <summary>
    /// Sets a list of entities to have a relation with an <see cref="owner"/> entity.
    /// </summary>
    /// <param name="owner">Owner of all provided relations.</param>
    /// <param name="relations">A list of relations to store the result in.</param>
    /// <param name="entities">A list of entities to add to the relations list.</param>
    [PublicAPI]
    public void SetRelations(
        Entity<EntityRelationsComponent?> owner,
        ICollection<EntityUid> relations,
        params ReadOnlySpan<Entity<EntityRelationsComponent?>?> entities)
    {
        if (_net.IsClient)
            return;

        Extensions.EnsureLength(ref _uidCache, relations.Count);
        relations.CopyTo(_uidCache, 0);
        foreach (var relation in _uidCache.AsSpan(0, relations.Count))
        {
            EntityUid? copy = relation;
            ClearRelation(owner, ref copy);
        }
        relations.Clear();

        foreach (var entity in entities)
        {
            if (entity == null)
                return;

            EntityUid? copy = null;
            SetRelation(owner, ref copy, entity.Value);
            relations.Add(copy.Value);
        }
    }

    /// <summary>
    /// Sets a dictionary of entities as keys to have a relation with an <see cref="owner"/> entity.
    /// </summary>
    /// <param name="owner">Owner of all provided relations.</param>
    /// <param name="relations">A set of relations to store the result in.</param>
    /// <param name="entities">A set of entities to add to the relations set.</param>
    [PublicAPI]
    public void SetRelations<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<EntityUid, T> relations,
        Dictionary<EntityUid, T> entities)
    {
        if (_net.IsClient)
            return;

        Extensions.EnsureLength(ref _uidCache, relations.Count);
        relations.Keys.CopyTo(_uidCache, 0);
        foreach (var relation in _uidCache.AsSpan(0, relations.Count))
        {
            EntityUid? copy = relation;
            ClearRelation(owner, ref copy);
        }
        relations.Clear();

        foreach (var (entity, value) in entities)
        {
            EntityUid? copy = null;
            SetRelation(owner, ref copy, entity);
            relations.Add(copy.Value, value);
        }
    }

    /// <summary>
    /// Clears all Entity Relations in the <see cref="relations"/> dictionary and assigns new ones
    /// from the <see cref="entities"/> dictionary.
    /// The cleared relation values are set to null.
    /// if the <see cref="T"/> key doesn't appear in the <see cref="entities"/> dictionary.
    /// The result is a dictionary with merged keys and pairs of relations that may be now empty.
    /// </summary>
    /// <param name="owner">Owner of all provided relations.</param>
    /// <param name="relations">A dictionary of relations to store the result in.</param>
    /// <param name="entities">A dictionary of entities to set into the dictionary.</param>
    [PublicAPI]
    public void SetRelations<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<T, EntityUid> relations,
        Dictionary<T, EntityUid> entities) where T : notnull
    {
        if (_net.IsClient)
            return;

        Extensions.EnsureLength(ref _uidCache, relations.Count);
        relations.Values.CopyTo(_uidCache, 0);
        foreach (var relation in _uidCache.AsSpan(0, relations.Count))
        {
            EntityUid? copy = relation;
            ClearRelation(owner, ref copy);
        }
        relations.Clear();

        foreach (var (key, entity) in entities)
        {
            EntityUid? copy = null;
            SetRelation(owner, ref copy, entity);
            relations.Add(key, copy.Value);
        }
    }

    /// <summary>
    /// Removes all relations to an entity.
    /// This deletes all links in other entities by raising <see cref="EntityRelationDeleteEvent"/>,
    /// making the entity unreferenced by any other components.
    /// </summary>
    /// <remarks>
    /// This method is called automatically during the deletion of an <see cref="EntityRelationsComponent"/> entity.
    /// </remarks>
    [PublicAPI]
    public void ClearRelations(EntityUid? relation, EntityRelationsComponent? relations = null)
    {
        if (_net.IsClient)
            return;

        if (relation == null)
            return;

        if (!_relationsQuery.Resolve(relation.Value, ref relations, false))
            return;

        ClearRelations((relation.Value, relations));
    }

    /// <summary>
    /// Removes all relations to an entity with <see cref="EntityRelationsComponent"/>.
    /// This deletes all links in other entities by raising <see cref="EntityRelationDeleteEvent"/>,
    /// making the entity unreferenced by any other components.
    /// </summary>
    /// <remarks>
    /// This method is called automatically during shutdown of the <see cref="EntityRelationsComponent"/> entity.
    /// </remarks>
    [PublicAPI]
    public void ClearRelations(Entity<EntityRelationsComponent?> ent)
    {
        if (_net.IsClient)
            return;

        if (!_relationsQuery.Resolve(ent.Owner, ref ent.Comp, false))
            return;

        var ev = new EntityRelationDeleteEvent(ent.Owner);
        foreach (var related in ent.Comp.Relations)
        {
            RaiseLocalEvent(related, ref ev);
        }

        if (MetaData(ent.Owner).EntityLifeStage >= EntityLifeStage.Terminating)
            return;

        var selfEv = new EntityRelationShutdownEvent();
        RaiseLocalEvent(ent.Owner, ref selfEv);
    }

    /// <summary>
    /// Removes a relation from an entity with <see cref="EntityRelationsComponent"/>.
    /// </summary>
    [PublicAPI]
    public void ClearRelation(Entity<EntityRelationsComponent?> ent, ref EntityUid? relation)
    {
        if (_net.IsClient)
            return;

        if (relation == null)
            return;

        if (!_relationsQuery.Resolve(ent.Owner, ref ent.Comp, false))
            return;

        ent.Comp.Relations.Remove(relation.Value);

        if (_relationsQuery.TryComp(relation.Value, out var relationComp))
            relationComp.Relations.Remove(ent.Owner);

        relation = null;
    }

    /// <summary>
    /// Removes a list of relations from an entity with <see cref="EntityRelationsComponent"/>.
    /// Collection is cleared after the call.
    /// </summary>
    [PublicAPI]
    public void ClearRelations(Entity<EntityRelationsComponent?> ent, ICollection<EntityUid> relations)
    {
        if (_net.IsClient)
            return;

        Extensions.EnsureLength(ref _uidCache, relations.Count);
        relations.CopyTo(_uidCache, 0);
        foreach (var relation in _uidCache.AsSpan(0, relations.Count))
        {
            EntityUid? copy = relation;
            ClearRelation(ent, ref copy);
        }
        relations.Clear();
    }

    /// <summary>
    /// Removes all dictionary keys of relations from an entity with <see cref="EntityRelationsComponent"/>.
    /// The dictionary is always cleared after the call.
    /// </summary>
    [PublicAPI]
    public void ClearRelations<T>(
        Entity<EntityRelationsComponent?> ent,
        Dictionary<EntityUid, T> relations)
    {
        if (_net.IsClient)
            return;

        Extensions.EnsureLength(ref _uidCache, relations.Count);
        relations.Keys.CopyTo(_uidCache, 0);
        foreach (var relation in _uidCache.AsSpan(0, relations.Count))
        {
            EntityUid? copy = relation;
            ClearRelation(ent, ref copy);
        }
        relations.Clear();
    }

    /// <summary>
    /// Removes all dictionary values relations from an entity with <see cref="EntityRelationsComponent"/>.
    /// The dictionary is always cleared after the call.
    /// </summary>
    [PublicAPI]
    public void ClearRelations<T>(
        Entity<EntityRelationsComponent?> ent,
        Dictionary<T, EntityUid> relations)
        where T : notnull
    {
        if (_net.IsClient)
            return;

        Extensions.EnsureLength(ref _uidCache, relations.Count);
        relations.Values.CopyTo(_uidCache, 0);
        foreach (var relation in _uidCache.AsSpan(0, relations.Count))
        {
            EntityUid? copy = relation;
            ClearRelation(ent, ref copy);
        }
        relations.Clear();
    }

    /// <summary>
    /// Removes a relation to a certain <paramref name="entity"/> from a collection of relations.
    /// </summary>
    [PublicAPI]
    public void ClearRelation(
        Entity<EntityRelationsComponent?> owner,
        ICollection<EntityUid> relations,
        Entity<EntityRelationsComponent?> entity)
    {
        if (_net.IsClient)
            return;

        if (!_relationsQuery.Resolve(owner.Owner, ref owner.Comp, false)
            || !_relationsQuery.Resolve(entity.Owner, ref entity.Comp, false))
            return;

        var count = 0;
        var relation = entity.Owner;

        Extensions.EnsureLength(ref _uidCache, relations.Count);
        relations.CopyTo(_uidCache, 0);
        foreach (var rel in _uidCache.AsSpan(0, relations.Count))
        {
            if (rel != relation)
                continue;

            EntityUid? copy = relation;
            ClearRelation(owner, ref copy);
            count++;
        }

        for (int i = 0; i < count; i++)
        {
            relations.Remove(relation);
        }
    }

    /// <summary>
    /// Removes a specific dictionary key relation from an entity with <see cref="EntityRelationsComponent"/>.
    /// </summary>
    [PublicAPI]
    public void ClearRelation<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<EntityUid, T> relations,
        Entity<EntityRelationsComponent?> entity)
    {
        if (_net.IsClient)
            return;

        if (!_relationsQuery.Resolve(owner.Owner, ref owner.Comp, false)
            || !_relationsQuery.Resolve(entity.Owner, ref entity.Comp, false))
            return;

        var relation = entity.Owner;
        if (!relations.ContainsKey(relation))
            return;

        EntityUid? copy = relation;
        ClearRelation(owner, ref copy);
        relations.Remove(relation);
    }

    /// <summary>
    /// Clears a specific dictionary value relation from an entity with <see cref="EntityRelationsComponent"/>.
    /// </summary>
    [PublicAPI]
    public void ClearRelation<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<T, EntityUid> relations,
        Entity<EntityRelationsComponent?> entity) where T : notnull
    {
        if (_net.IsClient)
            return;

        if (!_relationsQuery.Resolve(owner.Owner, ref owner.Comp, false)
            || !_relationsQuery.Resolve(entity.Owner, ref entity.Comp, false))
            return;

        var toRemove = new ValueList<T>(relations.Count);
        foreach (var (key, relation) in relations)
        {
            if (relation != entity.Owner)
                continue;

            EntityUid? copy = relation;
            ClearRelation(owner, ref copy);
            toRemove.Add(key);
        }

        foreach (var remove in toRemove)
        {
            relations.Remove(remove);
        }
    }

    /// <summary>
    /// Adds a relation between two entities with no condition checking.
    /// Used exclusively on component startup to not save any relations,
    /// but reconstruct them from custom components instead.
    /// </summary>
    public void AutoIncludeRelation(EntityUid owner, EntityUid? related)
    {
        if (_net.IsClient)
            return;

        if (related == null)
            return;

        DebugTools.Assert(MetaData(owner).EntityLifeStage == EntityLifeStage.Initializing);
        DebugTools.Assert(MetaData(related.Value).EntityLifeStage == EntityLifeStage.Initializing);
        EnsureComp<EntityRelationsComponent>(owner).Relations.Add(related.Value);
        EnsureComp<EntityRelationsComponent>(related.Value).Relations.Add(owner);
    }

    /// <summary>
    /// Adds a relation between an entity and a collection of entities with no condition checking.
    /// Used exclusively on component startup to not save any relations,
    /// but reconstruct them from custom components instead.
    /// </summary>
    public void AutoIncludeRelation(EntityUid owner, ICollection<EntityUid> related)
    {
        if (_net.IsClient)
            return;

        var ownerComp = EnsureComp<EntityRelationsComponent>(owner);
        DebugTools.Assert(MetaData(owner).EntityLifeStage == EntityLifeStage.Initializing);
        Extensions.EnsureLength(ref _uidCache, related.Count);
        related.CopyTo(_uidCache, 0);
        foreach (var rel in _uidCache.AsSpan(0, related.Count))
        {
            DebugTools.Assert(MetaData(rel).EntityLifeStage == EntityLifeStage.Initializing);
            ownerComp.Relations.Add(rel);
            EnsureComp<EntityRelationsComponent>(rel).Relations.Add(owner);
        }
    }

    /// <summary>
    /// Adds a relation between an entity and a dictionary of entities with no condition checking.
    /// Used exclusively on component startup to not save any relations,
    /// but reconstruct them from custom components instead.
    /// </summary>
    public void AutoIncludeRelation<T>(EntityUid owner, Dictionary<EntityUid, T> related)
    {
        if (_net.IsClient)
            return;

        var ownerComp = EnsureComp<EntityRelationsComponent>(owner);
        DebugTools.Assert(MetaData(owner).EntityLifeStage == EntityLifeStage.Initializing);
        Extensions.EnsureLength(ref _uidCache, related.Count);
        related.Keys.CopyTo(_uidCache, 0);
        foreach (var rel in _uidCache.AsSpan(0, related.Count))
        {
            DebugTools.Assert(MetaData(rel).EntityLifeStage == EntityLifeStage.Initializing);
            ownerComp.Relations.Add(rel);
            EnsureComp<EntityRelationsComponent>(rel).Relations.Add(owner);
        }
    }

    /// <summary>
    /// Adds a relation between an entity and a dictionary of entities with no condition checking.
    /// Used exclusively on component startup to not save any relations,
    /// but reconstruct them from custom components instead.
    /// </summary>
    public void AutoIncludeRelation<T>(EntityUid owner, Dictionary<T, EntityUid> related) where T : notnull
    {
        if (_net.IsClient)
            return;

        var ownerComp = EnsureComp<EntityRelationsComponent>(owner);
        DebugTools.Assert(MetaData(owner).EntityLifeStage == EntityLifeStage.Initializing);
        Extensions.EnsureLength(ref _uidCache, related.Count);
        related.Values.CopyTo(_uidCache, 0);
        foreach (var rel in _uidCache.AsSpan(0, related.Count))
        {
            DebugTools.Assert(MetaData(rel).EntityLifeStage == EntityLifeStage.Initializing);
            ownerComp.Relations.Add(rel);
            EnsureComp<EntityRelationsComponent>(rel).Relations.Add(owner);
        }
    }
}
