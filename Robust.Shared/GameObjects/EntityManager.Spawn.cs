using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using Robust.Shared.Collections;
using Robust.Shared.Containers;
using Robust.Shared.Maths;

namespace Robust.Shared.GameObjects;

public partial class EntityManager
{
    [Obsolete($"Call {nameof(SpawnAttachedTo)} directly or switch to {nameof(SpawnAtPosition)}.")]
    public EntityUid SpawnEntity(string? protoName, EntityCoordinates coordinates, ComponentRegistry? overrides = null)
        => SpawnAttachedTo(protoName, coordinates, overrides);

    [Obsolete($"Call {nameof(Spawn)} directly.")]
    public EntityUid SpawnEntity(string? protoName, MapCoordinates coordinates, ComponentRegistry? overrides = null)
        => Spawn(protoName, coordinates, overrides);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public EntityUid[] SpawnEntitiesAttachedTo(EntityCoordinates coordinates, params string?[] protoNames)
    {
        var ents = new EntityUid[protoNames.Length];
        for (var i = 0; i < protoNames.Length; i++)
        {
            ents[i] = SpawnAttachedTo(protoNames[i], coordinates);
        }
        return ents;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public EntityUid[] SpawnEntities(MapCoordinates coordinates, params string?[] protoNames)
    {
        var ents = new EntityUid[protoNames.Length];
        for (var i = 0; i < protoNames.Length; i++)
        {
            ents[i] = Spawn(protoNames[i], coordinates);
        }
        return ents;
    }

    public EntityUid[] SpawnEntities(MapCoordinates coordinates, string? prototype, int count)
    {
        var ents = new EntityUid[count];
        for (var i = 0; i < count; i++)
        {
            ents[i] = Spawn(prototype, coordinates);
        }
        return ents;
    }

    public EntityUid[] SpawnEntitiesAttachedTo(EntityCoordinates coordinates, params EntProtoId[] protoNames)
    {
        var ents = new EntityUid[protoNames.Length];
        for (var i = 0; i < protoNames.Length; i++)
        {
            ents[i] = SpawnAttachedTo(protoNames[i], coordinates);
        }
        return ents;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public EntityUid[] SpawnEntitiesAttachedTo(EntityCoordinates coordinates, List<string?> protoNames)
    {
        var ents = new EntityUid[protoNames.Count];
        for (var i = 0; i < protoNames.Count; i++)
        {
            ents[i] = SpawnAttachedTo(protoNames[i], coordinates);
        }
        return ents;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public EntityUid[] SpawnEntities(MapCoordinates coordinates, List<string?> protoNames)
    {
        var ents = new EntityUid[protoNames.Count];
        for (var i = 0; i < protoNames.Count; i++)
        {
            ents[i] = Spawn(protoNames[i], coordinates);
        }
        return ents;
    }

    public EntityUid[] SpawnEntitiesAttachedTo(EntityCoordinates coordinates, IEnumerable<EntProtoId> protoNames)
    {
        var ents = new ValueList<EntityUid>();

        foreach (var protoName in protoNames)
        {
            var uid = SpawnAttachedTo(protoName, coordinates);
            ents.Add(uid);
        }

        return ents.ToArray();
    }

    public virtual EntityUid SpawnAttachedTo(string? protoName, EntityCoordinates coordinates, ComponentRegistry? overrides = null, Angle rotation = default)
    {
        if (!coordinates.IsValid(this))
            throw new InvalidOperationException($"Tried to spawn entity {protoName} on invalid coordinates {coordinates}.");

        var entity = CreateEntityUninitialized(protoName, coordinates, overrides, rotation);
        InitializeAndStartEntity(entity, _xforms.GetMapId(coordinates));
        return entity;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public EntityUid Spawn(string? protoName = null, ComponentRegistry? overrides = null, bool doMapInit = true)
    {
        var entity = CreateEntityUninitialized(protoName, MapCoordinates.Nullspace, overrides);
        InitializeAndStartEntity(entity, doMapInit);
        return entity;
    }

    public virtual EntityUid Spawn(string? protoName, MapCoordinates coordinates, ComponentRegistry? overrides = null, Angle rotation = default!)
    {
        var entity = CreateEntityUninitialized(protoName, coordinates, overrides, rotation);
        InitializeAndStartEntity(entity, coordinates.MapId);
        return entity;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public EntityUid SpawnAtPosition(string? protoName, EntityCoordinates coordinates, ComponentRegistry? overrides = null)
        => SpawnAtPosition(protoName, coordinates, _xforms.GetWorldRotation(coordinates.EntityId), overrides);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public EntityUid SpawnAtPosition(string? protoName, EntityCoordinates coordinates, Angle rotation, ComponentRegistry? overrides = null)
        => Spawn(protoName, _xforms.ToMapCoordinates(coordinates), overrides, rotation: rotation);

    public bool TrySpawnNextTo(
        string? protoName,
        EntityUid target,
        [NotNullWhen(true)] out EntityUid? uid,
        TransformComponent? xform = null,
        ComponentRegistry? overrides = null)
    {
        uid = null;
        if (!TransformQuery.Resolve(target, ref xform))
            return false;

        if (!xform.ParentUid.IsValid())
            return false;

        if (_containers.TryGetContainingContainer(target, out var container))
            return TrySpawnInContainer(protoName, container, out uid, xform.MapUid, overrides);

        uid = SpawnNextToOrDrop(protoName, (target, xform), overrides: overrides);
        return true;
    }

    public bool TrySpawnInContainer(
        string? protoName,
        EntityUid containerUid,
        string containerId,
        [NotNullWhen(true)] out EntityUid? uid,
        ContainerManagerComponent? containerComp = null,
        ComponentRegistry? overrides = null)
    {
        uid = null;
        return _containers.TryGetContainer(containerUid, containerId, out var container, containerComp)
               && TrySpawnInContainer(protoName, container, out uid, overrides);
    }

    public bool TrySpawnInContainer(
        string? protoName,
        BaseContainer container,
        [NotNullWhen(true)] out EntityUid? uid,
        ComponentRegistry? overrides = null)
    {
        return TrySpawnInContainer(protoName, container, out uid, TransformQuery.Comp(container.Owner).MapUid, overrides);
    }

    /// <summary>
    /// Attempts to spawn an entity prototype in a container then initialize it once it has been successfully inserted into the container.
    /// Deletes the entity if it fails to insert.
    /// </summary>
    /// <returns>True if entity was spawned and inserted successfully</returns>
    public bool TrySpawnInContainer(
        string? protoName,
        BaseContainer container,
        [NotNullWhen(true)] out EntityUid? uid,
        EntityUid? mapUid,
        ComponentRegistry? overrides = null)
    {
        uid = CreateEntityUninitialized(protoName, out var meta, overrides);
        InitializeAndStartEntity((uid.Value, meta), doMapInit: false);

        if (!_containers.Insert(uid.Value, container))
        {
            DeleteEntity(uid);
            uid = null;
            return false;
        }

        MapInitSpawned(uid.Value, meta, mapUid);

        return true;
    }


    [Obsolete($"Call version with {nameof(EntProtoId)}, {nameof(Entity<>)}<{nameof(TransformComponent)}?>, and {nameof(Vector2)}. Some cases of this warning may be correctly converted when this method is removed.")]
    public EntityUid SpawnNextToOrDrop(string? protoName, EntityUid target, TransformComponent? xform = null, ComponentRegistry? overrides = null)
    {
        xform ??= TransformQuery.GetComponent(target);
        if (!xform.ParentUid.IsValid())
            return Spawn(protoName, overrides);

        var uid = CreateEntityUninitialized(protoName, out var meta, overrides);
        InitializeAndStartEntity((uid, meta), doMapInit: false);
        _xforms.DropNextTo(uid, target);

        MapInitSpawned(uid, meta, xform.MapUid);

        return uid;
    }

    public EntityUid SpawnNextToOrDrop(EntProtoId? protoName, Entity<TransformComponent?> target, Vector2 offset = default, ComponentRegistry? overrides = null)
    {
        if (!TransformQuery.Resolve(target, ref target.Comp) ||
            !target.Comp.ParentUid.IsValid())
            return Spawn(protoName, overrides);

        var uid = CreateEntityUninitialized(protoName, out var meta, overrides);
        InitializeAndStartEntity((uid, meta), false);
        _xforms.DropNextTo(uid, target, offset);

        MapInitSpawned(uid, meta, target.Comp.MapUid);

        return uid;
    }

    public EntityUid SpawnInContainerOrDrop(
        string? protoName,
        EntityUid containerUid,
        string containerId,
        TransformComponent? xform = null,
        ContainerManagerComponent? containerComp = null,
        ComponentRegistry? overrides = null)
    {
        return SpawnInContainerOrDrop(protoName, containerUid, containerId, out _, xform, containerComp, overrides);
    }

    public EntityUid SpawnInContainerOrDrop(
        string? protoName,
        EntityUid containerUid,
        string containerId,
        out bool inserted,
        TransformComponent? xform = null,
        ContainerManagerComponent? containerComp = null,
        ComponentRegistry? overrides = null)
    {
        xform ??= TransformQuery.Comp(containerUid);
        var uid = CreateEntityUninitialized(protoName, out var meta, overrides);
        InitializeAndStartEntity((uid, meta), doMapInit: false);

        inserted = _containers.InsertOrDrop((containerUid, containerComp, xform), uid, containerId);

        MapInitSpawned(uid, meta, xform.MapUid);

        return uid;
    }

    public EntityUid SpawnInContainerOrDrop(
        string? protoName,
        BaseContainer container,
        TransformComponent? xform = null,
        ComponentRegistry? overrides = null)
    {
        return SpawnInContainerOrDrop(protoName, container, out _, xform, overrides);
    }

    public EntityUid SpawnInContainerOrDrop(
        string? protoName,
        BaseContainer container,
        out bool inserted,
        TransformComponent? xform = null,
        ComponentRegistry? overrides = null)
    {
        xform ??= TransformQuery.Comp(container.Owner);
        var uid = CreateEntityUninitialized(protoName, out var meta, overrides);
        InitializeAndStartEntity((uid, meta), doMapInit: false);

        inserted = _containers.InsertOrDrop(uid, container);
        MapInitSpawned(uid, meta, xform.MapUid);

        return uid;
    }

    /// <summary>
    /// Map-initializes a newly spawned entity after it has been moved to its destination, if the map is initialized.
    /// </summary>
    private void MapInitSpawned(EntityUid uid, MetaDataComponent meta, EntityUid? mapUid)
    {
        // Event handlers may have deleted the entity while it was being inserted or dropped.
        if (meta.EntityLifeStage >= EntityLifeStage.Terminating)
            return;

        if (_mapSystem.IsInitialized(mapUid))
            RunMapInit(uid, meta);
    }

    #region Prediction

    public virtual EntityUid PredictedSpawnAttachedTo(string? protoName, EntityCoordinates coordinates, ComponentRegistry? overrides = null, Angle rotation = default)
    {
        return SpawnAttachedTo(protoName, coordinates, overrides, rotation);
    }

    public virtual EntityUid PredictedSpawn(string? protoName = null, ComponentRegistry? overrides = null, bool doMapInit = true)
    {
        return Spawn(protoName, overrides, doMapInit);
    }

    public virtual EntityUid PredictedSpawn(string? protoName, MapCoordinates coordinates, ComponentRegistry? overrides = null, Angle rotation = default!)
    {
        return Spawn(protoName, coordinates, overrides, rotation);
    }

    public virtual EntityUid PredictedSpawnAtPosition(string? protoName, EntityCoordinates coordinates, ComponentRegistry? overrides = null)
    {
        return SpawnAtPosition(protoName, coordinates, overrides);
    }

    public virtual EntityUid PredictedSpawnAtPosition(string? protoName, EntityCoordinates coordinates, Angle rotation, ComponentRegistry? overrides = null)
    {
        return SpawnAtPosition(protoName, coordinates, rotation, overrides);
    }

    public virtual bool PredictedTrySpawnNextTo(
        string? protoName,
        EntityUid target,
        [NotNullWhen(true)] out EntityUid? uid,
        TransformComponent? xform = null,
        ComponentRegistry? overrides = null)
    {
        return TrySpawnNextTo(protoName, target, out uid, xform, overrides);
    }

    public virtual bool PredictedTrySpawnInContainer(
        string? protoName,
        EntityUid containerUid,
        string containerId,
        [NotNullWhen(true)] out EntityUid? uid,
        ContainerManagerComponent? containerComp = null,
        ComponentRegistry? overrides = null)
    {
        return TrySpawnInContainer(protoName, containerUid, containerId, out uid, containerComp, overrides);
    }

    public virtual bool PredictedTrySpawnInContainer(
        string? protoName,
        BaseContainer container,
        [NotNullWhen(true)] out EntityUid? uid,
        ComponentRegistry? overrides = null)
    {
        return TrySpawnInContainer(protoName, container, out uid, overrides);
    }

    public virtual bool PredictedTrySpawnInContainer(
        string? protoName,
        BaseContainer container,
        [NotNullWhen(true)] out EntityUid? uid,
        EntityUid? mapUid,
        ComponentRegistry? overrides = null)
    {
        return TrySpawnInContainer(protoName, container, out uid, mapUid, overrides);
    }

    [Obsolete($"Call version with {nameof(EntProtoId)}, {nameof(Entity<>)}<{nameof(TransformComponent)}?>, and {nameof(Vector2)}. Some cases of this warning may be correctly converted when this method is removed.")]
    public virtual EntityUid PredictedSpawnNextToOrDrop(string? protoName, EntityUid target, TransformComponent? xform = null, ComponentRegistry? overrides = null)
    {
        return SpawnNextToOrDrop(protoName, target, xform, overrides);
    }

    public virtual EntityUid PredictedSpawnNextToOrDrop(EntProtoId? protoName, Entity<TransformComponent?> target, Vector2 offset = default, ComponentRegistry? overrides = null)
    {
        return SpawnNextToOrDrop(protoName, target, offset, overrides);
    }

    public virtual EntityUid PredictedSpawnInContainerOrDrop(
        string? protoName,
        EntityUid containerUid,
        string containerId,
        TransformComponent? xform = null,
        ContainerManagerComponent? containerComp = null,
        ComponentRegistry? overrides = null)
    {
        return SpawnInContainerOrDrop(protoName, containerUid, containerId, xform, containerComp, overrides);
    }

    public virtual EntityUid PredictedSpawnInContainerOrDrop(
        string? protoName,
        EntityUid containerUid,
        string containerId,
        out bool inserted,
        TransformComponent? xform = null,
        ContainerManagerComponent? containerComp = null,
        ComponentRegistry? overrides = null)
    {
        return SpawnInContainerOrDrop(protoName,
            containerUid,
            containerId,
            out inserted,
            xform,
            containerComp,
            overrides);
    }

    public virtual EntityUid PredictedSpawnInContainerOrDrop(
        string? protoName,
        BaseContainer container,
        TransformComponent? xform = null,
        ComponentRegistry? overrides = null)
    {
        return SpawnInContainerOrDrop(protoName, container, xform, overrides);
    }

    public virtual EntityUid PredictedSpawnInContainerOrDrop(
        string? protoName,
        BaseContainer container,
        out bool inserted,
        TransformComponent? xform = null,
        ComponentRegistry? overrides = null)
    {
        return SpawnInContainerOrDrop(protoName,
            container,
            out inserted,
            xform,
            overrides);
    }

    /// <summary>
    /// Flags an entity as being a predicted spawn and should be deleted when its corresponding tick comes in.
    /// </summary>
    public virtual void FlagPredicted(Entity<MetaDataComponent?> ent)
    {

    }

    #endregion
}
