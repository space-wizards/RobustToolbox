using System;
using System.Collections.Generic;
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
    public void SetRelation(
        Entity<EntityRelationsComponent?> owner,
        ref EntityRelation relation,
        Entity<EntityRelationsComponent?>? entity)
    {
        DebugTools.Assert(owner.Owner != entity,
            $"Entity {ToPrettyString(owner.Owner)} attempted to set an {nameof(EntityRelation)} to itself!");

        if (!entity.HasValue)
        {
            if (relation.Entity != null)
                ClearRelation(owner, ref relation);

            relation.Entity = null;
            return;
        }

        var ent = entity.Value;

        // TODO add EnsureComp methods to EntityQuery
        if (!_relationsQuery.Resolve(ent.Owner, ref ent.Comp, false))
            EnsureComp(ref ent);

        if (!_relationsQuery.Resolve(owner.Owner, ref owner.Comp, false))
            EnsureComp(ref owner);

        if (relation.Entity != null)
            ClearRelation(owner, ref relation);

        relation.Entity = entity;
        ent.Comp!.Relations.Add(new EntityRelation(owner));
        owner.Comp!.Relations.Add(relation);
    }

    /// <inheritdoc cref="SetRelation(Entity{EntityRelationsComponent?}, ref EntityRelation, Entity{EntityRelationsComponent?}?)"/>
    public void SetRelation(
        Entity<EntityRelationsComponent?> owner,
        ref EntityRelation? relation,
        Entity<EntityRelationsComponent?>? entity)
    {
        var copy = relation ?? EntityRelation.Null;
        SetRelation(owner, ref copy, entity);
        relation = copy;
    }

    /// <summary>
    /// Sets a relation between the <see cref="entity"/> and the <see cref="owner"/>
    /// and adds the entity to a collection of <see cref="relations"/>.
    /// </summary>
    /// <param name="owner">Owner of a collection of relations.</param>
    /// <param name="relations">A collection of relations to store the result in.</param>
    /// <param name="entity">An entity that will become related to <see cref="owner"/> and stored in <see cref="relations"/>.</param>
    public void AddRelation(
        Entity<EntityRelationsComponent?> owner,
        ICollection<EntityRelation> relations,
        Entity<EntityRelationsComponent?>? entity)
    {
        var copy = EntityRelation.Null;
        SetRelation(owner, ref copy, entity);
        relations.Add(copy);
    }

    /// <summary>
    /// Sets a relation between the <see cref="entity"/> and the <see cref="owner"/>
    /// and adds the entity to a dictionary of <see cref="relations"/> together with a <see cref="value"/>.
    /// </summary>
    /// <param name="owner">Owner of all provided relations.</param>
    /// <param name="relations">A set of relations to store the result in.</param>
    /// <param name="entity">An entity that will become related to <see cref="owner"/> and stored in <see cref="relations"/>.</param>
    /// <param name="value">The value to add paired with the new relation.</param>
    public void AddRelation<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<EntityRelation, T> relations,
        Entity<EntityRelationsComponent?>? entity,
        T value)
    {
        var copy = EntityRelation.Null;
        SetRelation(owner, ref copy, entity);
        relations.Add(copy, value);
    }

    /// <summary>
    /// Sets a relation between the <see cref="entity"/> and the <see cref="owner"/>
    /// and adds the entity to a dictionary of <see cref="relations"/> together with a <see cref="key"/>.
    /// </summary>
    /// <param name="owner">Owner of all provided relations.</param>
    /// <param name="relations">A set of relations to store the result in.</param>
    /// <param name="entity">An entity that will become related to <see cref="owner"/> and stored in <see cref="relations"/>.</param>
    /// <param name="key">The key to add paired with the new relation.</param>
    public void AddRelation<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<T, EntityRelation> relations,
        Entity<EntityRelationsComponent?>? entity,
        T key) where T : notnull
    {
        var copy = EntityRelation.Null;
        SetRelation(owner, ref copy, entity);
        relations.Add(key, copy);
    }

    /// <summary>
    /// Sets a list of entities to have a relation with an <see cref="owner"/> entity.
    /// </summary>
    /// <param name="owner">Owner of all provided relations.</param>
    /// <param name="relations">A list of relations to store the result in.</param>
    /// <param name="entities">A list of entities to add to the relations list.</param>
    public void AddRelations(
        Entity<EntityRelationsComponent?> owner,
        ICollection<EntityRelation> relations,
        ICollection<EntityUid> entities)
    {
        if (!_relationsQuery.Resolve(owner.Owner, ref owner.Comp, false))
            EnsureComp(ref owner);

        foreach (var entity in entities)
        {
            DebugTools.Assert(owner.Owner != entity,
                $"Entity {ToPrettyString(owner.Owner)} attempted to set an {nameof(EntityRelation)} to itself!");

            var relation = EntityRelation.Null;
            SetRelation(owner, ref relation, entity);
            relations.Add(relation);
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
    public void AddRelations(
        Entity<EntityRelationsComponent?> owner,
        ICollection<EntityRelation> relations,
        params ReadOnlySpan<Entity<EntityRelationsComponent?>?> entities)
    {
        if (!_relationsQuery.Resolve(owner.Owner, ref owner.Comp, false))
            EnsureComp(ref owner);

        foreach (var entity in entities)
        {
            DebugTools.Assert(owner.Owner != entity,
                $"Entity {ToPrettyString(owner.Owner)} attempted to set an {nameof(EntityRelation)} to itself!");

            var relation = EntityRelation.Null;
            SetRelation(owner, ref relation, entity);
            relations.Add(relation);
        }
    }

    /// <summary>
    /// Sets a dictionary of entities as keys to have a relation with an <see cref="owner"/> entity.
    /// </summary>
    /// <param name="owner">Owner of all provided relations.</param>
    /// <param name="relations">A set of relations to store the result in.</param>
    /// <param name="entities">A set of entities to add to the relations set.</param>
    public void AddRelations<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<EntityRelation, T> relations,
        Dictionary<EntityUid, T> entities)
    {
        if (!_relationsQuery.Resolve(owner.Owner, ref owner.Comp, false))
            EnsureComp(ref owner);

        foreach (var (entity, value) in entities)
        {
            DebugTools.Assert(owner.Owner != entity,
                $"Entity {ToPrettyString(owner.Owner)} attempted to set an {nameof(EntityRelation)} to itself!");

            var relation = EntityRelation.Null;
            SetRelation(owner, ref relation, entity);
            relations.Add(relation, value);
        }
    }

    /// <summary>
    /// Sets a dictionary of entities as values to have a relation with an <see cref="owner"/> entity.
    /// </summary>
    /// <param name="owner">Owner of all provided relations.</param>
    /// <param name="relations">A set of relations to store the result in.</param>
    /// <param name="entities">A set of entities to add to the relations set.</param>
    public void AddRelations<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<T, EntityRelation> relations,
        Dictionary<T, EntityUid> entities) where T : notnull
    {
        if (!_relationsQuery.Resolve(owner.Owner, ref owner.Comp, false))
            EnsureComp(ref owner);

        foreach (var (key, entity) in entities)
        {
            DebugTools.Assert(owner.Owner != entity,
                $"Entity {ToPrettyString(owner.Owner)} attempted to set an {nameof(EntityRelation)} to itself!");

            var relation = EntityRelation.Null;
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
    public void SetRelations(
        Entity<EntityRelationsComponent?> owner,
        ICollection<EntityRelation> relations,
        ICollection<EntityUid> entities)
    {
        Extensions.EnsureLength(ref _relationCache, relations.Count);
        relations.CopyTo(_relationCache, 0);
        foreach (var relation in _relationCache.AsSpan(0, relations.Count))
        {
            var copy = relation;
            ClearRelation(owner, ref copy);
        }
        relations.Clear();

        Extensions.EnsureLength(ref _uidCache, entities.Count);
        entities.CopyTo(_uidCache, 0);
        foreach (var entity in _uidCache.AsSpan(0, entities.Count))
        {
            var copy = EntityRelation.Null;
            SetRelation(owner, ref copy, entity);
            relations.Add(copy);
        }
    }

    /// <summary>
    /// Sets a list of entities to have a relation with an <see cref="owner"/> entity.
    /// </summary>
    /// <param name="owner">Owner of all provided relations.</param>
    /// <param name="relations">A list of relations to store the result in.</param>
    /// <param name="entities">A list of entities to add to the relations list.</param>
    public void SetRelations(
        Entity<EntityRelationsComponent?> owner,
        ICollection<EntityRelation> relations,
        params ReadOnlySpan<Entity<EntityRelationsComponent?>?> entities)
    {
        Extensions.EnsureLength(ref _relationCache, relations.Count);
        relations.CopyTo(_relationCache, 0);
        foreach (var relation in _relationCache.AsSpan(0, relations.Count))
        {
            var copy = relation;
            ClearRelation(owner, ref copy);
        }
        relations.Clear();

        foreach (var entity in entities)
        {
            var copy = EntityRelation.Null;
            SetRelation(owner, ref copy, entity);
            relations.Add(copy);
        }
    }

    /// <summary>
    /// Sets a dictionary of entities as keys to have a relation with an <see cref="owner"/> entity.
    /// </summary>
    /// <param name="owner">Owner of all provided relations.</param>
    /// <param name="relations">A set of relations to store the result in.</param>
    /// <param name="entities">A set of entities to add to the relations set.</param>
    public void SetRelations<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<EntityRelation, T> relations,
        Dictionary<EntityUid, T> entities)
    {
        Extensions.EnsureLength(ref _relationCache, relations.Count);
        relations.Keys.CopyTo(_relationCache, 0);
        foreach (var relation in _relationCache.AsSpan(0, relations.Count))
        {
            var copy = relation;
            ClearRelation(owner, ref copy);
        }
        relations.Clear();

        foreach (var (entity, value) in entities)
        {
            var copy = EntityRelation.Null;
            SetRelation(owner, ref copy, entity);
            relations.Add(copy, value);
        }
    }

    /// <summary>
    /// Clears all <see cref="EntityRelation"/>s in the <see cref="relations"/> dictionary and assigns new ones
    /// from the <see cref="entities"/> dictionary.
    /// The cleared relation values are set to <see cref="EntityRelation.Null"/>
    /// if the <see cref="T"/> key doesn't appear in the <see cref="entities"/> dictionary.
    /// The result is a dictionary with merged keys and pairs of relations that may be now empty.
    /// </summary>
    /// <param name="owner">Owner of all provided relations.</param>
    /// <param name="relations">A dictionary of relations to store the result in.</param>
    /// <param name="entities">A dictionary of entities to set into the dictionary.</param>
    public void SetRelations<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<T, EntityRelation> relations,
        Dictionary<T, EntityUid> entities) where T : notnull
    {
        Extensions.EnsureLength(ref _relationCache, relations.Count);
        relations.Values.CopyTo(_relationCache, 0);
        foreach (var relation in _relationCache.AsSpan(0, relations.Count))
        {
            var copy = relation;
            ClearRelation(owner, ref copy);
        }
        relations.Clear();

        foreach (var (key, entity) in entities)
        {
            var copy = EntityRelation.Null;
            SetRelation(owner, ref copy, entity);
            relations.Add(key, copy);
        }
    }

    /// <summary>
    /// Removes all relations to an <see cref="EntityRelation"/>.
    /// This deletes all links in other entities by raising <see cref="EntityRelationDeleteEvent"/>,
    /// making the entity unreferenced by any other components.
    /// </summary>
    /// <remarks>
    /// This method is called automatically during the deletion of an <see cref="EntityRelationsComponent"/> entity.
    /// </remarks>
    public void ClearRelations(EntityRelation relation, EntityRelationsComponent? relations = null)
    {
        if (relation.Entity == null)
            return;

        if (!_relationsQuery.Resolve(relation.Entity.Value, ref relations, false))
            return;

        ClearRelations((relation.Entity.Value, relations));
    }

    /// <summary>
    /// Removes all relations to an entity with <see cref="EntityRelationsComponent"/>.
    /// This deletes all links in other entities by raising <see cref="EntityRelationDeleteEvent"/>,
    /// making the entity unreferenced by any other components.
    /// </summary>
    /// <remarks>
    /// This method is called automatically during shutdown of the <see cref="EntityRelationsComponent"/> entity.
    /// </remarks>
    public void ClearRelations(Entity<EntityRelationsComponent?> ent)
    {
        if (!_relationsQuery.Resolve(ent.Owner, ref ent.Comp, false))
            return;

        var ev = new EntityRelationDeleteEvent(new EntityRelation(ent.Owner));
        foreach (var related in ent.Comp.Relations)
        {
            if (!related.Entity.HasValue)
                continue;

            RaiseLocalEvent(related.Entity.Value, ref ev);
        }

        if (MetaData(ent.Owner).EntityLifeStage >= EntityLifeStage.Terminating)
            return;

        var selfEv = new EntityRelationShutdownEvent();
        RaiseLocalEvent(ent.Owner, ref selfEv);
    }

    /// <summary>
    /// Removes a relation from an entity with <see cref="EntityRelationsComponent"/>.
    /// The relation is set to <see cref="EntityRelation.Null"/> after the call.
    /// </summary>
    public void ClearRelation(Entity<EntityRelationsComponent?> ent, ref EntityRelation relation)
    {
        if (relation.Entity == null)
            return;

        if (!_relationsQuery.Resolve(ent.Owner, ref ent.Comp, false))
            return;

        ent.Comp.Relations.Remove(relation);

        if (_relationsQuery.TryComp(relation.Entity.Value, out var relationComp))
            relationComp.Relations.Remove(new EntityRelation(ent.Owner));

        relation = EntityRelation.Null;
    }

    /// <summary>
    /// Removes a relation from an entity with <see cref="EntityRelationsComponent"/>.
    /// The relation is set to null after the call.
    /// </summary>
    public void ClearRelation(Entity<EntityRelationsComponent?> ent, ref EntityRelation? relation)
    {
        if (relation == null)
            return;

        var copy = relation.Value;
        ClearRelation(ent, ref copy);
        relation = null;
    }

    /// <summary>
    /// Removes a list of relations from an entity with <see cref="EntityRelationsComponent"/>.
    /// Collection is cleared after the call.
    /// </summary>
    public void ClearRelations(Entity<EntityRelationsComponent?> ent, ICollection<EntityRelation> relations)
    {
        Extensions.EnsureLength(ref _relationCache, relations.Count);
        relations.CopyTo(_relationCache, 0);
        foreach (var relation in _relationCache.AsSpan(0, relations.Count))
        {
            var copy = relation;
            ClearRelation(ent, ref copy);
        }
        relations.Clear();
    }

    /// <summary>
    /// Removes all dictionary keys of relations from an entity with <see cref="EntityRelationsComponent"/>.
    /// The dictionary is always cleared after the call.
    /// </summary>
    public void ClearRelations<T>(
        Entity<EntityRelationsComponent?> ent,
        Dictionary<EntityRelation, T> relations)
    {
        Extensions.EnsureLength(ref _relationCache, relations.Count);
        relations.Keys.CopyTo(_relationCache, 0);
        foreach (var relation in _relationCache.AsSpan(0, relations.Count))
        {
            var copy = relation;
            ClearRelation(ent, ref copy);
        }
        relations.Clear();
    }

    /// <summary>
    /// Removes all dictionary values relations from an entity with <see cref="EntityRelationsComponent"/>.
    /// The dictionary is always cleared after the call.
    /// </summary>
    public void ClearRelations<T>(
        Entity<EntityRelationsComponent?> ent,
        Dictionary<T, EntityRelation> relations)
        where T : notnull
    {
        Extensions.EnsureLength(ref _relationCache, relations.Count);
        relations.Values.CopyTo(_relationCache, 0);
        foreach (var relation in _relationCache.AsSpan(0, relations.Count))
        {
            var copy = relation;
            ClearRelation(ent, ref copy);
        }
        relations.Clear();
    }

    /// <summary>
    /// Removes a relation to a certain <paramref name="entity"/> from a collection of relations.
    /// </summary>
    public void ClearRelation(
        Entity<EntityRelationsComponent?> owner,
        ICollection<EntityRelation> relations,
        Entity<EntityRelationsComponent?> entity)
    {
        if (!_relationsQuery.Resolve(owner.Owner, ref owner.Comp, false)
            || !_relationsQuery.Resolve(entity.Owner, ref entity.Comp, false))
            return;

        var count = 0;
        var relation = new EntityRelation(entity.Owner);

        Extensions.EnsureLength(ref _relationCache, relations.Count);
        relations.CopyTo(_relationCache, 0);
        foreach (var rel in _relationCache.AsSpan(0, relations.Count))
        {
            if (rel != relation)
                continue;

            var copy = relation;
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
    public void ClearRelation<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<EntityRelation, T> relations,
        Entity<EntityRelationsComponent?> entity)
    {
        if (!_relationsQuery.Resolve(owner.Owner, ref owner.Comp, false)
            || !_relationsQuery.Resolve(entity.Owner, ref entity.Comp, false))
            return;

        var relation = new EntityRelation(entity.Owner);
        if (!relations.ContainsKey(relation))
            return;

        var copy = relation;
        ClearRelation(owner, ref copy);
        relations.Remove(relation);
    }

    /// <summary>
    /// Clears a specific dictionary value relation from an entity with <see cref="EntityRelationsComponent"/>.
    /// </summary>
    public void ClearRelation<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<T, EntityRelation> relations,
        Entity<EntityRelationsComponent?> entity) where T : notnull
    {
        if (!_relationsQuery.Resolve(owner.Owner, ref owner.Comp, false)
            || !_relationsQuery.Resolve(entity.Owner, ref entity.Comp, false))
            return;

        var toRemove = new ValueList<T>(relations.Count);
        foreach (var (key, relation) in relations)
        {
            if (relation.Entity != entity.Owner)
                continue;

            var copy = relation;
            ClearRelation(owner, ref copy);
            toRemove.Add(key);
        }

        foreach (var remove in toRemove)
        {
            relations.Remove(remove);
        }
    }

    /// <summary>
    /// Checks if an entity is contained in the specified list of relations.
    /// </summary>
    public bool HasRelation(List<EntityRelation> relations, EntityUid? entity)
    {
        DebugTools.Assert(_relationsQuery.HasComp(entity));
        return relations.Contains(new EntityRelation(entity));
    }

    /// <summary>
    /// Checks if an entity is contained in the specified set of relations.
    /// </summary>
    public bool HasRelation(HashSet<EntityRelation> relations, EntityUid? entity)
    {
        DebugTools.Assert(_relationsQuery.HasComp(entity));
        return relations.Contains(new EntityRelation(entity));
    }

    /// <summary>
    /// Checks if an entity is contained in the specified dictionary of relations as a key.
    /// </summary>
    public bool HasRelation<T>(Dictionary<EntityRelation, T> relations, EntityUid? entity)
    {
        DebugTools.Assert(_relationsQuery.HasComp(entity));
        return relations.ContainsKey(new EntityRelation(entity));
    }

    /// <summary>
    /// Checks if an entity is contained in the specified dictionary of relations as a value.
    /// </summary>
    public bool HasRelation<T>(Dictionary<T, EntityRelation> relations, EntityUid? entity) where T : notnull
    {
        DebugTools.Assert(_relationsQuery.HasComp(entity));
        return relations.ContainsValue(new EntityRelation(entity));
    }
}
