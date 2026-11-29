using System.Collections.Generic;
using System.Diagnostics;
using Robust.Shared.Collections;
using Robust.Shared.Utility;

namespace Robust.Shared.GameObjects;

public partial class EntityManager
{
    /// <inheritdoc/>
    public void SetRelation(
        Entity<EntityRelationsComponent?> owner,
        ref EntityRelation relation,
        Entity<EntityRelationsComponent?>? entity)
    {
        var oldRelation = relation;
        SetRelationInternal(owner, ref relation, entity);
    }

    /// <inheritdoc/>
    public void AddRelations(
        Entity<EntityRelationsComponent?> owner,
        HashSet<EntityRelation> relations,
        params Entity<EntityRelationsComponent?>?[] entities)
    {
        AddRelationsInternal(owner, relations, false, entities);

        foreach (var relation in entities)
        {
            if (relation == null)
                continue;

            var relEnt = relation.Value;
            if (!_relationsQuery.Resolve(relEnt.Owner, ref relEnt.Comp, false))
                continue;

            DirtyRelations(relEnt);
        }

        DirtyRelations(owner);
    }

    private void AddRelationsInternal(
        Entity<EntityRelationsComponent?> owner,
        HashSet<EntityRelation> relations,
        bool local = false,
        params Entity<EntityRelationsComponent?>?[] entities)
    {
        if (!_relationsQuery.Resolve(owner.Owner, ref owner.Comp, false))
            EnsureComponent(ref owner);

        foreach (var entity in entities)
        {
            DebugTools.Assert(owner.Owner != entity,
                $"Entity {ToPrettyString(owner.Owner)} attempted to set an {nameof(EntityRelation)} to itself!");

            var relation = EntityRelation.Null;
            SetRelationInternal(owner, ref relation, entity, local);
            relations.Add(relation);
        }
    }

    /// <inheritdoc/>
    public void AddRelations<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<EntityRelation, T> relations,
        Dictionary<EntityUid, T> entities)
    {
        AddRelationsInternal(owner, relations, entities);

        foreach (var relation in entities.Keys)
        {
            if (!_relationsQuery.TryComp(relation, out var entityRelations))
                continue;

            DirtyRelations((relation, entityRelations));
        }

        DirtyRelations(owner);
    }

    private void AddRelationsInternal<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<EntityRelation, T> relations,
        Dictionary<EntityUid, T> entities,
        bool local = false)
    {
        if (!_relationsQuery.Resolve(owner.Owner, ref owner.Comp, false))
            EnsureComponent(ref owner);

        foreach (var (entity, value) in entities)
        {
            DebugTools.Assert(owner.Owner != entity,
                $"Entity {ToPrettyString(owner.Owner)} attempted to set an {nameof(EntityRelation)} to itself!");

            var relation = EntityRelation.Null;
            SetRelationInternal(owner, ref relation, entity, local);
            relations.Add(relation, value);
        }
    }

    /// <inheritdoc/>
    public void AddRelations<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<T, EntityRelation> relations,
        Dictionary<T, EntityUid> entities) where T : notnull
    {
        AddRelationsInternal(owner, relations, entities);

        foreach (var relation in entities.Values)
        {
            if (!_relationsQuery.TryComp(relation, out var entityRelations))
                continue;

            DirtyRelations((relation, entityRelations));
        }

        DirtyRelations(owner);
    }

    private void AddRelationsInternal<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<T, EntityRelation> relations,
        Dictionary<T, EntityUid> entities,
        bool local = false) where T : notnull
    {
        if (!_relationsQuery.Resolve(owner.Owner, ref owner.Comp, false))
            EnsureComponent(ref owner);

        foreach (var (key, entity) in entities)
        {
            DebugTools.Assert(owner.Owner != entity,
                $"Entity {ToPrettyString(owner.Owner)} attempted to set an {nameof(EntityRelation)} to itself!");

            var relation = EntityRelation.Null;
            SetRelationInternal(owner, ref relation, entity, local);
            relations.Add(key, relation);
        }
    }

    /// <inheritdoc/>
    public void SetRelations(
        Entity<EntityRelationsComponent?> owner,
        List<EntityRelation> relations,
        List<EntityUid> entities)
    {
        ClearRelationsInternal(owner, relations);
        RemoveRelationCompsIfEmpty(relations);
        AddRelationsInternal(owner, relations, entities);
        DirtyRelationsCollection(relations);
    }

    /// <inheritdoc/>
    public void SetRelations(
        Entity<EntityRelationsComponent?> owner,
        HashSet<EntityRelation> relations,
        HashSet<EntityUid> entities)
    {
        ClearRelationsInternal(owner, relations);
        AddRelationsInternal(owner, relations, entities);
        RemoveRelationCompsIfEmpty(relations);
        DirtyRelationsCollection(relations);
    }

    /// <inheritdoc/>
    public void SetRelations<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<EntityRelation, T> relations,
        Dictionary<EntityUid, T> entities)
    {
        ClearRelationsInternal(owner, relations);
        AddRelationsInternal(owner, relations, entities);
    }

    /// <inheritdoc/>
    public void SetRelations<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<T, EntityRelation> relations,
        Dictionary<T, EntityUid> entities)
        where T : notnull
    {
        ClearRelationsInternal(owner, relations);
        AddRelationsInternal(owner, relations, entities);
    }

    /// <inheritdoc/>
    public void ClearRelations(EntityRelation relation, EntityRelationsComponent? relations = null)
    {
        if (relation.Entity == null)
            return;

        if (!_relationsQuery.Resolve(relation.Entity.Value, ref relations))
            return;

        ClearRelationsInternal((relation.Entity.Value, relations));
    }

    private void ClearRelationsInternal(Entity<EntityRelationsComponent?> ent, bool local = false)
    {
        if (!_relationsQuery.Resolve(ent.Owner, ref ent.Comp))
            return;

        var ev = new EntityRelationDeleteEvent(new EntityRelation(ent.Owner));
        var list = local ? ent.Comp.LocalRelations : ent.Comp.Relations;
        foreach (var related in list)
        {
            if (!related.Entity.HasValue)
                continue;

            EventBus.RaiseLocalEvent(related.Entity.Value, ref ev);
        }

        if (MetaQuery.Comp(ent.Owner).EntityLifeStage >= EntityLifeStage.Terminating)
            return;

        var selfEv = new EntityRelationShutdownEvent();
        EventBus.RaiseLocalEvent(ent.Owner, ref selfEv);
    }

    /// <inheritdoc/>
    public void ClearRelations(Entity<EntityRelationsComponent?> ent)
    {
        var relation = new EntityRelation(ent.Owner);
        ClearRelations(relation, ent.Comp);
    }

    /// <inheritdoc/>
    public void ClearRelations(Entity<EntityRelationsComponent?> ent, List<EntityRelation> relations, bool remove = true)
    {
        ClearRelationsInternal(ent, relations);
        RemoveRelationCompIfEmpty(ref ent);
        RemoveRelationCompsIfEmpty(relations);
        if (remove)
            relations.Clear();
        else
        {
            var count = relations.Count;
            relations.Clear();
            for (int i = 0; i < count; i++)
            {
                relations.Add(EntityRelation.Null);
            }
        }
    }

    /// <summary>
    /// Cuts a list of connections from an entity without modifying the list nor removing any components.
    /// </summary>
    private void ClearRelationsInternal(Entity<EntityRelationsComponent?> ent, List<EntityRelation> relations, bool local = false)
    {
        foreach (var relation in relations)
        {
            var copy = relation;
            ClearRelationInternal(ent, ref copy, local);
        }
    }

    /// <inheritdoc/>
    public void ClearRelations(Entity<EntityRelationsComponent?> ent, HashSet<EntityRelation> relations)
    {
        ClearRelationsInternal(ent, relations);
        RemoveRelationCompIfEmpty(ref ent);
        RemoveRelationCompsIfEmpty(relations);
        relations.Clear();
        DirtyRelations(ent);
    }

    /// <summary>
    /// Cuts a list of connections from an entity without modifying the list nor removing any components.
    /// </summary>
    private void ClearRelationsInternal(Entity<EntityRelationsComponent?> ent, HashSet<EntityRelation> relations, bool local = false)
    {
        foreach (var relation in relations)
        {
            var copy = relation;
            ClearRelationInternal(ent, ref copy, local);
        }
    }

    /// <inheritdoc/>
    public void ClearRelations<T>(Entity<EntityRelationsComponent?> ent, Dictionary<EntityRelation, T> relations)
    {
        ClearRelationsInternal(ent, relations);
        RemoveRelationCompIfEmpty(ref ent);
        RemoveRelationCompsIfEmpty(relations);
        relations.Clear();
        DirtyRelations(ent);
    }

    private void ClearRelationsInternal<T>(Entity<EntityRelationsComponent?> ent, Dictionary<EntityRelation, T> relations, bool local = false)
    {
        foreach (var relation in relations.Keys)
        {
            var copy = relation;
            ClearRelationInternal(ent, ref copy, local);
        }
        relations.Clear();
    }

    /// <inheritdoc/>
    public void ClearRelations<T>(Entity<EntityRelationsComponent?> ent, Dictionary<T, EntityRelation> relations, bool removeKeys = true) where T : notnull
    {
        ClearRelationsInternal(ent, relations);
        RemoveRelationCompIfEmpty(ref ent);
        RemoveRelationCompsIfEmpty(relations);
        if (removeKeys)
        {
            relations.Clear();
        }
        else
        {
            foreach (var relation in relations.Keys)
            {
                relations[relation] = EntityRelation.Null;
            }
        }
    }

    private void ClearRelationsInternal<T>(Entity<EntityRelationsComponent?> ent, Dictionary<T, EntityRelation> relations, bool local = false) where T : notnull
    {
        foreach (var relation in relations.Values)
        {
            var copy = relation;
            ClearRelationInternal(ent, ref copy, local);
        }
    }

    /// <inheritdoc/>
    public void ClearRelation(
        Entity<EntityRelationsComponent?> owner,
        List<EntityRelation> relations,
        Entity<EntityRelationsComponent?> entity)
    {
        ClearRelationInternal(owner, relations, entity);
        RemoveRelationCompIfEmpty(ref owner);
        RemoveRelationCompIfEmpty(ref entity);
        DirtyRelations(owner);
        DirtyRelations(entity);
    }

    private void ClearRelationInternal(
        Entity<EntityRelationsComponent?> owner,
        List<EntityRelation> relations,
        Entity<EntityRelationsComponent?> entity,
        bool local = false)
    {
        if (!_relationsQuery.Resolve(owner.Owner, ref owner.Comp)
            || !_relationsQuery.Resolve(entity.Owner, ref entity.Comp))
            return;

        var count = 0;
        var relation = new EntityRelation(entity.Owner);
        foreach (var rel in relations)
        {
            if (rel != relation)
                continue;

            var copy = relation;
            ClearRelationInternal(owner, ref copy, local);
            count++;
        }

        for (int i = 0; i < count; i++)
        {
            relations.Remove(relation);
        }
    }

    /// <inheritdoc/>
    public void ClearRelation(
        Entity<EntityRelationsComponent?> owner,
        HashSet<EntityRelation> relations,
        Entity<EntityRelationsComponent?> entity)
    {
        ClearRelationInternal(owner, relations, entity);
        RemoveRelationCompIfEmpty(ref owner);
        RemoveRelationCompIfEmpty(ref entity);
        DirtyRelations(owner);
        DirtyRelations(entity);
    }

    private void ClearRelationInternal(
        Entity<EntityRelationsComponent?> owner,
        HashSet<EntityRelation> relations,
        Entity<EntityRelationsComponent?> entity,
        bool local = false)
    {
        if (!_relationsQuery.Resolve(owner.Owner, ref owner.Comp)
            || !_relationsQuery.Resolve(entity.Owner, ref entity.Comp))
            return;

        var relation = new EntityRelation(entity.Owner);
        if (!relations.Contains(relation))
            return;

        var copy = relation;
        ClearRelationInternal(owner, ref copy, local);
        relations.Remove(relation);
    }

    /// <inheritdoc/>
    public void ClearRelation<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<EntityRelation, T> relations,
        Entity<EntityRelationsComponent?> entity)
    {
        ClearRelationInternal(owner, relations, entity);
        RemoveRelationCompIfEmpty(ref owner);
        RemoveRelationCompIfEmpty(ref entity);
        DirtyRelations(owner);
        DirtyRelations(entity);
    }

    private void ClearRelationInternal<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<EntityRelation, T> relations,
        Entity<EntityRelationsComponent?> entity,
        bool local = false)
    {
        if (!_relationsQuery.Resolve(owner.Owner, ref owner.Comp)
            || !_relationsQuery.Resolve(entity.Owner, ref entity.Comp))
            return;

        var relation = new EntityRelation(entity.Owner);
        if (!relations.ContainsKey(relation))
            return;

        var copy = relation;
        ClearRelationInternal(owner, ref copy, local);
        relations.Remove(relation);
    }

    /// <inheritdoc/>
    public void ClearRelation<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<T, EntityRelation> relations,
        Entity<EntityRelationsComponent?> entity,
        bool removeKey = false) where T : notnull
    {
        ClearRelationInternal(owner, relations, entity, removeKey);
        RemoveRelationCompIfEmpty(ref owner);
        RemoveRelationCompIfEmpty(ref entity);
        DirtyRelations(owner);
        DirtyRelations(entity);
    }

    private void ClearRelationInternal<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<T, EntityRelation> relations,
        Entity<EntityRelationsComponent?> entity,
        bool removeKey = false,
        bool local = false) where T : notnull
    {
        if (!_relationsQuery.Resolve(owner.Owner, ref owner.Comp)
            || !_relationsQuery.Resolve(entity.Owner, ref entity.Comp))
            return;

        var toRemove = new ValueList<T>(relations.Count);
        foreach (var (key, relation) in relations)
        {
            if (relation.Entity != entity.Owner)
                continue;

            var copy = relation;
            ClearRelationInternal(owner, ref copy, local);
            toRemove.Add(key);
        }

        foreach (var remove in toRemove)
        {
            if (removeKey)
                relations.Remove(remove);
            else
                relations[remove] = EntityRelation.Null;
        }
    }

    // -- Local relations --

    /// <inheritdoc/>
    public void SetLocalRelation(
        Entity<EntityRelationsComponent?> owner,
        ref EntityRelation relation,
        Entity<EntityRelationsComponent?>? entity)
    {
        AssertLocalRelations(owner, entity);
        SetRelationInternal(owner, ref relation, entity, true);
    }

    /// <inheritdoc/>
    public void SetLocalRelation(
        Entity<EntityRelationsComponent?> owner,
        ref EntityRelation? relation,
        Entity<EntityRelationsComponent?>? entity)
    {
        AssertLocalRelations(owner, entity);
        var copy = relation ?? EntityRelation.Null;
        SetRelationInternal(owner, ref copy, entity, true);
        relation = copy;
    }

    /// <inheritdoc/>
    public void AddLocalRelation(
        Entity<EntityRelationsComponent?> owner,
        List<EntityRelation> relations,
        Entity<EntityRelationsComponent?>? entity)
    {
        AssertLocalRelations(owner, entity);
        var copy = EntityRelation.Null;
        SetRelationInternal(owner, ref copy, entity, true);
        relations.Add(copy);
    }

    /// <inheritdoc/>
    public void AddLocalRelation(
        Entity<EntityRelationsComponent?> owner,
        HashSet<EntityRelation> relations,
        Entity<EntityRelationsComponent?>? entity)
    {
        AssertLocalRelations(owner, entity);
        var copy = EntityRelation.Null;
        SetRelationInternal(owner, ref copy, entity, true);
        relations.Add(copy);
    }

    /// <inheritdoc/>
    public void AddLocalRelation<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<EntityRelation, T> relations,
        Entity<EntityRelationsComponent?>? entity,
        T value)
    {
        AssertLocalRelations(owner, entity);
        var copy = EntityRelation.Null;
        SetRelationInternal(owner, ref copy, entity, true);
        relations.Add(copy, value);
    }

    /// <inheritdoc/>
    public void AddLocalRelation<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<T, EntityRelation> relations,
        Entity<EntityRelationsComponent?>? entity,
        T key) where T : notnull
    {
        AssertLocalRelations(owner, entity);
        var copy = EntityRelation.Null;
        SetRelationInternal(owner, ref copy, entity, true);
        relations.Add(key, copy);
    }

    /// <inheritdoc/>
    public void AddLocalRelations(
        Entity<EntityRelationsComponent?> owner,
        List<EntityRelation> relations,
        List<EntityUid> entities)
    {
        AssertLocalRelations(owner, entities);
        ClearRelationsInternal(owner, relations, true);
        AddRelationsInternal(owner, relations, entities, true);
    }

    /// <inheritdoc/>
    public void AddLocalRelations(
        Entity<EntityRelationsComponent?> owner,
        HashSet<EntityRelation> relations,
        HashSet<EntityUid> entities)
    {
        AssertLocalRelations(owner, entities);
        ClearRelationsInternal(owner, relations, true);
        AddRelationsInternal(owner, relations, entities, true);
    }

    /// <inheritdoc/>
    public void AddLocalRelations(
        Entity<EntityRelationsComponent?> owner,
        List<EntityRelation> relations,
        params Entity<EntityRelationsComponent?>?[] entities)
    {
        AssertLocalRelations(owner, entities);
        ClearRelationsInternal(owner, relations, true);
        AddRelationsInternal(owner, relations, true, entities);
    }

    /// <inheritdoc/>
    public void AddLocalRelations(
        Entity<EntityRelationsComponent?> owner,
        HashSet<EntityRelation> relations,
        params Entity<EntityRelationsComponent?>?[] entities)
    {
        AssertLocalRelations(owner, entities);
        ClearRelationsInternal(owner, relations, true);
        AddRelationsInternal(owner, relations, true, entities);
    }

    /// <inheritdoc/>
    public void AddLocalRelations<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<EntityRelation, T> relations,
        Dictionary<EntityUid, T> entities)
    {
        AssertLocalRelations(owner, entities);
        ClearRelationsInternal(owner, relations, true);
        AddRelationsInternal(owner, relations, entities, true);
    }

    /// <inheritdoc/>
    public void AddLocalRelations<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<T, EntityRelation> relations,
        Dictionary<T, EntityUid> entities) where T : notnull
    {
        AssertLocalRelations(owner, entities);
        ClearRelationsInternal(owner, relations, true);
        AddRelationsInternal(owner, relations, entities, true);
    }

    /// <inheritdoc/>
    public void SetLocalRelations(
        Entity<EntityRelationsComponent?> owner,
        List<EntityRelation> relations,
        List<EntityUid> entities)
    {
        ClearRelationsInternal(owner, relations, true);
        AddRelationsInternal(owner, relations, entities, true);
    }

    /// <inheritdoc/>
    public void SetLocalRelations(
        Entity<EntityRelationsComponent?> owner,
        HashSet<EntityRelation> relations,
        HashSet<EntityUid> entities)
    {
        ClearRelationsInternal(owner, relations, true);
        AddRelationsInternal(owner, relations, entities, true);
    }

    /// <inheritdoc/>
    public void SetLocalRelations<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<EntityRelation, T> relations,
        Dictionary<EntityUid, T> entities)
    {
        ClearRelationsInternal(owner, relations, true);
        AddRelationsInternal(owner, relations, entities, true);
    }

    /// <inheritdoc/>
    public void SetLocalRelations<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<T, EntityRelation> relations,
        Dictionary<T, EntityUid> entities) where T : notnull
    {
        ClearRelationsInternal(owner, relations, true);
        AddRelationsInternal(owner, relations, entities, true);
    }

    /// <inheritdoc/>
    public void ClearLocalRelations(EntityRelation relation, EntityRelationsComponent? relations = null)
    {
        if (relation.Entity == null)
            return;

        if (!_relationsQuery.Resolve(relation.Entity.Value, ref relations))
            return;

        ClearRelationsInternal((relation.Entity.Value, relations), true);
    }

    /// <inheritdoc/>
    public void ClearLocalRelations(Entity<EntityRelationsComponent?> ent)
    {
        ClearRelationsInternal(ent, true);
    }

    /// <inheritdoc/>
    public void ClearLocalRelation(Entity<EntityRelationsComponent?> ent, ref EntityRelation relation)
    {
        ClearRelationInternal(ent, ref relation, true);
    }

    /// <inheritdoc/>
    public void ClearLocalRelation(Entity<EntityRelationsComponent?> ent, ref EntityRelation? relation)
    {
        var copy = relation ?? EntityRelation.Null;
        ClearRelationInternal(ent, ref copy, true);
        relation = copy;
    }

    /// <inheritdoc/>
    public void ClearLocalRelations(Entity<EntityRelationsComponent?> ent, List<EntityRelation> relations)
    {
        ClearRelationsInternal(ent, relations, true);
    }

    /// <inheritdoc/>
    public void ClearLocalRelations(Entity<EntityRelationsComponent?> ent, HashSet<EntityRelation> relations)
    {
        ClearRelationsInternal(ent, relations, true);
    }

    /// <inheritdoc/>
    public void ClearLocalRelations<T>(Entity<EntityRelationsComponent?> ent, Dictionary<EntityRelation, T> relations)
    {
        ClearRelationsInternal(ent, relations, true);
    }

    /// <inheritdoc/>
    public void ClearLocalRelations<T>(Entity<EntityRelationsComponent?> ent, Dictionary<T, EntityRelation> relations) where T : notnull
    {
        ClearRelationsInternal(ent, relations, true);
    }

    /// <inheritdoc/>
    public void ClearLocalRelation(
        Entity<EntityRelationsComponent?> owner,
        List<EntityRelation> relations,
        Entity<EntityRelationsComponent?> entity)
    {
        ClearRelationInternal(owner, relations, entity, true);
    }

    /// <inheritdoc/>
    public void ClearLocalRelation(
        Entity<EntityRelationsComponent?> owner,
        HashSet<EntityRelation> relations,
        Entity<EntityRelationsComponent?> entity)
    {
        ClearRelationInternal(owner, relations, entity, true);
    }

    /// <inheritdoc/>
    public void ClearLocalRelation<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<EntityRelation, T> relations,
        Entity<EntityRelationsComponent?> entity)
    {
        ClearRelationInternal(owner, relations, entity, true);
    }

    /// <inheritdoc/>
    public void ClearLocalRelation<T>(
        Entity<EntityRelationsComponent?> owner,
        Dictionary<T, EntityRelation> relations,
        Entity<EntityRelationsComponent?> entity,
        bool removeKey = false) where T : notnull
    {
        ClearRelationInternal(owner, relations, entity, removeKey, true);
    }
}
