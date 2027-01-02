using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using JetBrains.Annotations;
using Robust.Shared.Containers;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Utility;

namespace Robust.Shared.GameObjects;

public abstract partial class SharedTransformSystem
{
    #region Anchoring

    internal void ReAnchor(
        EntityUid uid,
        TransformComponent xform,
        MapGridComponent oldGrid,
        MapGridComponent newGrid,
        Vector2i oldTilePos,
        Vector2i tilePos,
        EntityUid oldGridUid,
        EntityUid newGridUid,
        TransformComponent oldGridXform,
        TransformComponent newGridXform,
        Angle rotation)
    {
        var meta = MetaData(uid);
        var localRotation = xform.LocalRotation + rotation;
        var coordinates = new EntityCoordinates(newGridUid, tilePos + newGrid.TileSizeHalfVector);

        Unanchor(uid, xform, reanchoring: true);
        SetCoordinates((uid, xform, meta), coordinates, localRotation);
        AnchorEntityResolved((uid, xform, meta), (newGridUid, newGrid), tilePos);

        DebugTools.Assert(XformQuery.GetComponent(oldGridUid).MapID == XformQuery.GetComponent(newGridUid).MapID);
        DebugTools.Assert(xform._anchored);

    }

    [Obsolete("Use Entity<T> variant")]
    public bool AnchorEntity(
        EntityUid uid,
        TransformComponent xform,
        EntityUid gridUid,
        MapGridComponent grid,
        Vector2i tileIndices)
    {
        return AnchorEntity((uid, xform, MetaData(uid)), (gridUid, grid), tileIndices);
    }

    /// <summary>
    ///     Moves an entity to the specified grid tile and attempts to anchor it there.
    /// </summary>
    /// <returns>Whether the entity is anchored after this call.</returns>
    public bool AnchorEntity(
        Entity<TransformComponent?, MetaDataComponent?> entity,
        Entity<MapGridComponent> grid,
        Vector2i tileIndices)
    {
        var (uid, xform, meta) = entity;
        if (!Resolve(uid, ref xform, ref meta))
            return false;

        return AnchorEntityResolved((uid, xform, meta), grid, tileIndices);
    }

    /// <summary>
    ///     Moves an entity to the specified tile and attempts to anchor it there.
    /// </summary>
    /// <returns>Whether the entity is anchored after this call.</returns>
    public bool AnchorEntity(Entity<TransformComponent?, MetaDataComponent?> entity, TileRef tile)
    {
        var (uid, xform, meta) = entity;
        if (!Resolve(uid, ref xform, ref meta))
            return false;

        return AnchorEntityResolved((uid, xform, meta), tile);
    }

    /// <summary>
    ///     Moves an entity to the specified coordinates and attempts to anchor it there.
    /// </summary>
    /// <returns>Whether the entity is anchored after this call.</returns>
    public bool AnchorEntity(Entity<TransformComponent?, MetaDataComponent?> entity, EntityCoordinates coordinates)
    {
        var (uid, xform, meta) = entity;
        if (!Resolve(uid, ref xform, ref meta))
            return false;

        return AnchorEntityResolved((uid, xform, meta), coordinates);
    }

    /// <summary>
    ///     Moves an entity to the specified map coordinates and attempts to anchor it there.
    /// </summary>
    /// <returns>Whether the entity is anchored after this call.</returns>
    public bool AnchorEntity(Entity<TransformComponent?, MetaDataComponent?> entity, MapCoordinates coordinates)
    {
        var (uid, xform, meta) = entity;
        if (!Resolve(uid, ref xform, ref meta))
            return false;

        return AnchorEntityResolved((uid, xform, meta), coordinates);
    }

    private bool AnchorEntityResolved(Entity<TransformComponent, MetaDataComponent> entity, TileRef tile)
    {
        if (!_gridQuery.TryGetComponent(tile.GridUid, out var grid))
            return entity.Comp1.Anchored;

        return AnchorEntityResolved(entity, (tile.GridUid, grid), tile.GridIndices);
    }

    private bool AnchorEntityResolved(Entity<TransformComponent, MetaDataComponent> entity, EntityCoordinates coordinates)
    {
        var (uid, xform, _) = entity;
        var wasAnchored = xform._anchored;

        if (TryGetTargetAnchor(coordinates, out var grid, out var tile))
            return AnchorEntityResolved(entity, grid, tile);

        if (wasAnchored)
            Unanchor(uid, xform, setPhysics: false);

        SetCoordinates(entity, coordinates);
        if (wasAnchored)
            _physics.TrySetBodyType(uid, BodyType.Dynamic, xform: xform);

        return xform.Anchored;
    }

    private bool AnchorEntityResolved(Entity<TransformComponent, MetaDataComponent> entity, MapCoordinates coordinates)
    {
        var (uid, xform, _) = entity;
        var wasAnchored = xform._anchored;

        if (TryGetTargetAnchor(coordinates, out var grid, out var tile))
            return AnchorEntityResolved(entity, grid, tile);

        if (wasAnchored)
            Unanchor(uid, xform, setPhysics: false);

        SetMapCoordinates((entity.Owner, entity.Comp1), coordinates);
        if (wasAnchored)
            _physics.TrySetBodyType(uid, BodyType.Dynamic, xform: xform);

        return xform.Anchored;
    }

    /// <summary>
    /// Checks whether the entity is already in the target anchort spot.
    /// </summary>
    private bool IsSameValidAnchor(
        Entity<TransformComponent> entity,
        Entity<MapGridComponent> grid,
        Vector2i tileIndices)
    {
        if (!entity.Comp._anchored)
            return false;

        if (!TryGetCurrentAnchor(entity, out var oldGridUid, out _, out var oldTile))
            return false;

        return oldGridUid == grid.Owner
               && oldTile == tileIndices
               && _map.IsAnchored(grid, tileIndices, entity.Owner);
    }

    /// <summary>
    /// The actual authoritative anchoring method.
    /// </summary>
    private bool AnchorEntityResolved(
        Entity<TransformComponent, MetaDataComponent> entity,
        Entity<MapGridComponent> grid,
        Vector2i tileIndices,
        bool snapToTileCenter = true)
    {
        var (uid, xform, meta) = entity;
        var wasAnchored = xform._anchored;
        if (IsSameValidAnchor((uid, xform), grid, tileIndices))
            return true;

        if (wasAnchored)
            Unanchor(uid, xform, setPhysics: false);

        if (snapToTileCenter)
        {
            var pos = new EntityCoordinates(grid, _map.GridTileToLocal(grid, grid, tileIndices).Position);
            SetCoordinates((uid, xform, meta), pos);
        }
        else if (xform.ParentUid != grid.Owner)
        {
            var localPos = Vector2.Transform(GetMapCoordinates(xform).Position, GetInvWorldMatrix(grid.Owner));
            SetCoordinates((uid, xform, meta), new EntityCoordinates(grid, localPos), unanchor: false);
        }

        if (!_map.AddToSnapGridCell(grid, grid, tileIndices, uid))
        {
            DebugTools.Assert(!xform.Anchored);
            if (wasAnchored)
                _physics.TrySetBodyType(uid, BodyType.Dynamic, xform: xform);

            return xform.Anchored;
        }

        xform._anchored = true;
        DirtyField(uid, xform, nameof(TransformComponent.Anchored), meta);

        _physics.TrySetBodyType(uid, BodyType.Static, xform: xform);

        if (xform.Running)
        {
            var ev = new AnchorStateChangedEvent(uid, xform);
            RaiseLocalEvent(uid, ref ev, true);
        }

        return true;
    }

    private bool TryGetTargetAnchor(EntityCoordinates coordinates, out Entity<MapGridComponent> grid, out Vector2i tile)
    {
        if (_gridQuery.TryGetComponent(coordinates.EntityId, out var gridComp))
        {
            grid = (coordinates.EntityId, gridComp);
            tile = _map.TileIndicesFor(grid, coordinates);
            return true;
        }

        var worldPos = Vector2.Transform(coordinates.Position, GetWorldMatrix(coordinates.EntityId));
        return TryGetTargetAnchor(new MapCoordinates(worldPos, GetMapId(coordinates)), out grid, out tile);
    }

    private bool TryGetTargetAnchor(MapCoordinates coordinates, out Entity<MapGridComponent> grid, out Vector2i tile)
    {
        if (_map.TryFindGridAt(coordinates, out var gridUid, out var gridComp))
        {
            grid = (gridUid, gridComp);
            tile = _map.TileIndicesFor(grid, coordinates);
            return true;
        }

        grid = default;
        tile = default;
        return false;
    }

    [Obsolete("Use Entity<T> variants")]
    public bool AnchorEntity(EntityUid uid, TransformComponent xform, MapGridComponent grid)
    {
        return AnchorEntity((uid, xform, MetaData(uid)), (grid.Owner, grid));
    }

    public bool AnchorEntity(EntityUid uid)
    {
        return AnchorEntity(uid, XformQuery.GetComponent(uid));
    }

    public bool AnchorEntity(EntityUid uid, TransformComponent xform)
    {
        return AnchorEntity((uid, xform, MetaData(uid)));
    }

    /// <summary>
    ///     Attempts to anchor or unanchor an entity at its current position.
    /// </summary>
    /// <returns>Whether the entity is anchored after this call.</returns>
    [Obsolete("Use AnchorEntity")]
    public bool TryAnchor(EntityUid uid, bool value, TransformComponent? xform = null)
    {
        MetaDataComponent? meta = null;
        if (!Resolve(uid, ref xform, ref meta))
            return false;

        return TryAnchorResolved((uid, xform, meta), value);
    }

    /// <summary>
    ///     Attempts to anchor or unanchor an entity at its current position.
    /// </summary>
    /// <returns>Whether the entity is anchored after this call.</returns>
    public bool TryAnchor(Entity<TransformComponent?, MetaDataComponent?> entity, bool value)
    {
        var (uid, xform, meta) = entity;
        if (!Resolve(uid, ref xform, ref meta))
            return false;

        return TryAnchorResolved((uid, xform, meta), value);
    }

    private bool TryAnchorResolved(Entity<TransformComponent, MetaDataComponent> entity, bool value)
    {
        if (!entity.Comp1.Initialized)
        {
            entity.Comp1._anchored = value;
            return entity.Comp1.Anchored;
        }

        return value
            ? AnchorEntityResolved(entity)
            : Unanchor(entity.Owner, entity.Comp1);
    }

    /// <summary>
    ///     Attempts to anchor an entity at its current map position without snapping it to the tile center.
    /// </summary>
    /// <returns>Whether the entity is anchored after this call.</returns>
    public bool AnchorEntity(Entity<TransformComponent?, MetaDataComponent?> entity, Entity<MapGridComponent>? grid = null)
    {
        var (uid, xform, meta) = entity;
        if (!Resolve(uid, ref xform, ref meta))
            return false;

        return AnchorEntityResolved((uid, xform, meta), grid);
    }

    private bool AnchorEntityResolved(Entity<TransformComponent, MetaDataComponent> entity, Entity<MapGridComponent>? grid = null)
    {
        var xform = entity.Comp1;
        if (grid == null)
        {
            if (xform.GridUid is { } gridUid && _gridQuery.TryGetComponent(gridUid, out var gridComp))
            {
                grid = (gridUid, gridComp);
            }
            else
            {
                var coords = GetMapCoordinates(xform);
                if (!_map.TryFindGridAt(coords, out gridUid, out gridComp))
                    return xform.Anchored;

                grid = (gridUid, gridComp);
            }
        }
        else if (grid.Value.Owner != xform.GridUid && grid.Value.Owner != xform.ParentUid)
        {
            var coords = GetMapCoordinates(xform);
            if (!_map.TryFindGridAt(coords, out var currentGridUid, out _) || currentGridUid != grid.Value.Owner)
            {
                Log.Error($"Tried to anchor entity {Name(entity)} to a grid ({grid.Value.Owner}) that it is not currently on");
                return xform.Anchored;
            }
        }

        var tileIndices = grid.Value.Owner == xform.ParentUid
            ? _map.TileIndicesFor(grid.Value, xform.Coordinates)
            : _map.TileIndicesFor(grid.Value, GetMapCoordinates(xform));

        return AnchorEntityResolved(entity, grid.Value, tileIndices, snapToTileCenter: true);
    }

    internal void SetAnchored(Entity<TransformComponent> entity, bool value)
    {
        // Internal just because of this shenanigan.
        if (!entity.Comp.Initialized)
        {
            entity.Comp._anchored = value;
            return;
        }

        if (value)
        {
            TryAnchorResolved((entity.Owner, entity.Comp, MetaData(entity.Owner)), true);
        }
        else
        {
            TryAnchorResolved((entity.Owner, entity.Comp, MetaData(entity.Owner)), false);
        }
    }

    private bool TryGetCurrentAnchor(
        Entity<TransformComponent> entity,
        out EntityUid? gridUid,
        [NotNullWhen(true)] out MapGridComponent? grid,
        out Vector2i? tile)
    {
        gridUid = null;
        grid = null;
        tile = null;

        if (!entity.Comp._anchored)
            return false;

        if (!entity.Comp.ParentUid.IsValid() || !_gridQuery.TryGetComponent(entity.Comp.ParentUid, out grid))
            return false;

        gridUid = entity.Comp.ParentUid;
        tile = _map.TileIndicesFor(entity.Comp.ParentUid, grid, entity.Comp.Coordinates);
        return true;
    }

    /// <summary>
    ///     Unanchors an entity.
    /// </summary>
    /// <returns>Whether the entity is anchored after this call.</returns>
    public bool Unanchor(EntityUid uid)
    {
        return Unanchor(uid, XformQuery.GetComponent(uid));
    }

    /// <summary>
    ///     Unanchors an entity.
    /// </summary>
    /// <returns>Whether the entity is anchored after this call.</returns>
    public bool Unanchor(EntityUid uid, TransformComponent xform, bool setPhysics = true, bool reanchoring = false)
    {
        if (!xform._anchored)
            return false;

        DirtyField(uid, xform, nameof(TransformComponent.Anchored));
        xform._anchored = false;

        if (setPhysics)
            _physics.TrySetBodyType(uid, BodyType.Dynamic, xform: xform);

        if (xform.LifeStage < ComponentLifeStage.Initialized)
            return xform.Anchored;

        if (_gridQuery.TryGetComponent(xform.GridUid, out var grid))
        {
            var tileIndices = _map.TileIndicesFor(xform.GridUid.Value, grid, xform.Coordinates);
            _map.RemoveFromSnapGridCell(xform.GridUid.Value, grid, tileIndices, uid);
        }

        if (!xform.Running)
            return xform.Anchored;

        var ev = new AnchorStateChangedEvent(uid, xform, reanchoring: reanchoring);
        RaiseLocalEvent(uid, ref ev, true);
        return xform.Anchored;
    }

    #endregion

    #region Contains

    /// <summary>
    ///     Checks whether the first entity or one of it's children is the parent of some other entity.
    /// </summary>
    public bool ContainsEntity(EntityUid parent, Entity<TransformComponent?> child)
    {
        if (!Resolve(child.Owner, ref child.Comp))
            return false;

        if (!child.Comp.ParentUid.IsValid())
            return false;

        if (parent == child.Comp.ParentUid)
            return true;

        if (!XformQuery.TryGetComponent(child.Comp.ParentUid, out var parentXform))
            return false;

        return ContainsEntity(parent, (child.Comp.ParentUid, parentXform));
    }

    /// <summary>
    /// Checks whether the given component is the parent of the entity without having to fetch the child's
    /// transform component.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsParentOf(TransformComponent parent, EntityUid child)
    {
        return parent._children.Contains(child);
    }

    #endregion

    #region Component Lifetime

    internal (EntityUid?, MapId) InitializeMapUid(EntityUid uid, TransformComponent xform)
    {
        if (xform._mapIdInitialized)
            return (xform.MapUid, xform.MapID);

        if (xform.ParentUid.IsValid())
        {
            (xform.MapUid, xform.MapID) = InitializeMapUid(xform.ParentUid, Transform(xform.ParentUid));
        }
        else if (_mapQuery.TryComp(uid, out var mapComp))
        {
            if (mapComp.MapId == MapId.Nullspace)
            {
#if !EXCEPTION_TOLERANCE
                throw new Exception("Transform is initialising before map ids have been assigned?");
#else
                Log.Error($"Transform is initialising before map ids have been assigned?");
                _map.AssignMapId((uid, mapComp));
#endif
            }

            xform.MapUid = uid;
            xform.MapID = mapComp.MapId;
        }
        else
        {
            xform.MapUid = null;
            xform.MapID = MapId.Nullspace;
        }

        xform._mapIdInitialized = true;
        return (xform.MapUid, xform.MapID);
    }

    private void OnCompInit(EntityUid uid, TransformComponent component, ComponentInit args)
    {
        InitializeMapUid(uid, component);

        // Has to be done if _parent is set from ExposeData.
        if (component.ParentUid.IsValid())
        {
            // Note that _children is a HashSet<EntityUid>,
            // so duplicate additions (which will happen) don't matter.

            var parentXform = XformQuery.GetComponent(component.ParentUid);
            if (parentXform.LifeStage > ComponentLifeStage.Running || LifeStage(component.ParentUid) > EntityLifeStage.MapInitialized)
            {
                var msg = $"Attempted to re-parent to a terminating object. Entity: {ToPrettyString(component.ParentUid)}, new parent: {ToPrettyString(uid)}";
#if EXCEPTION_TOLERANCE
                Log.Error(msg);
                Del(uid);
#else
                throw new InvalidOperationException(msg);
#endif
            }

            parentXform.AddChild(uid);
        }

        InitializeGridUid(uid, component);
        component.MatricesDirty = true;

        DebugTools.Assert(component._gridUid == uid || !HasComp<MapGridComponent>(uid));
        if (!component._anchored)
            return;

        Entity<MapGridComponent>? grid = null;

        // First try find grid via parent:
        if (component.GridUid == component.ParentUid && TryComp(component.ParentUid, out MapGridComponent? gridComp))
        {
            grid = (component.ParentUid, gridComp);
        }
        else
        {
            // Entity may not be directly parented to the grid (e.g., spawned using some relative entity coordinates)
            // in that case, we attempt to attach to a grid.
            var pos = new MapCoordinates(GetWorldPosition(component), component.MapID);
            if (_map.TryFindGridAt(pos, out var gridUid, out gridComp))
                grid = (gridUid, gridComp);
        }

        if (grid == null)
        {
            Unanchor(uid, component);
            return;
        }

        if (!AnchorEntity((uid, component), grid))
            component._anchored = false;
    }

    internal void InitializeGridUid(
        EntityUid uid,
        TransformComponent xform)
    {
        if (xform._gridInitialized)
            return;

        if (_gridQuery.HasComponent(uid))
        {
            xform._gridUid = uid;
            xform._gridInitialized = true;
            return;
        }

        // We don't set _gridInitialized to true unless the transform (and hence entity) is already being initialized,
        // as otherwise the current entity's grid component might just not have been added yet.
        //
        // We don't just return early, on the off chance that what is happening here is some convoluted entity
        // initialization pasta, where an an entity has been attached to an un-initialized entity on an already
        // initialized grid. In that case, the newly attached entity needs to be able to figure out the new grid id.
        // AFAIK this shouldn't happen anymore, but might as well keep this just in case.
        if (xform.LifeStage >= ComponentLifeStage.Initializing)
            xform._gridInitialized = true;

        if (!xform._parent.IsValid())
            return;

        var parentXform = XformQuery.GetComponent(xform._parent);
        InitializeGridUid(xform._parent, parentXform);
        xform._gridUid = parentXform._gridUid;
    }

    private void OnCompStartup(EntityUid uid, TransformComponent xform, ComponentStartup args)
    {
        // TODO PERFORMANCE remove AnchorStateChangedEvent and EntParentChangedMessage events here.

        // I hate this. Apparently some entities rely on this to perform their initialization logic (e.g., power
        // receivers or lights?). Those components should just do their own init logic, instead of wasting time raising
        // this event on every entity that gets created.
        if (xform.Anchored)
        {
            DebugTools.Assert(xform.ParentUid == xform.GridUid && xform.ParentUid.IsValid());
            var anchorEv = new AnchorStateChangedEvent(uid, xform);
            RaiseLocalEvent(uid, ref anchorEv, true);
        }

        // I hate this too. Once again, required for shit like containers because they CBF doing their own init logic
        // and rely on parent changed messages instead. Might also be used by broadphase stuff?
        var parentEv = new EntParentChangedMessage(uid, null, null, xform);
        RaiseLocalEvent(uid, ref parentEv, true);

        var ev = new TransformStartupEvent((uid, xform));
        RaiseLocalEvent(uid, ref ev, true);

        DebugTools.Assert(!xform.NoLocalRotation || xform.LocalRotation == 0, $"NoRot entity has a non-zero local rotation. entity: {ToPrettyString(uid)}");
    }

    #endregion

    #region GridId

    /// <inheritdoc cref="SetGridId(Entity{TransformComponent,MetaDataComponent},EntityUid?)"/>
    public void SetGridId(EntityUid uid, TransformComponent xform, EntityUid? gridId, EntityQuery<TransformComponent>? xformQuery = null)
    {
        SetGridId((uid, xform, MetaData(uid)), gridId);
    }

    /// <summary>
    /// Sets <see cref="TransformComponent.GridUid"/> for the entity and any children. Note that this does not dirty
    /// the component, as this is implicitly networked via the transform hierarchy.
    /// </summary>
    public void SetGridId(Entity<TransformComponent, MetaDataComponent?> ent, EntityUid? gridId)
    {
        if (!ent.Comp1._gridInitialized || ent.Comp1._gridUid == gridId || ent.Comp1.GridUid == ent.Owner)
            return;

        DebugTools.Assert(!HasComp<MapGridComponent>(ent.Owner) || gridId == ent.Owner);

        // ReSharper disable once ReturnValueOfPureMethodIsNotUsed
        _metaQuery.ResolveInternal(ent.Owner, ref ent.Comp2);
        if ((ent.Comp2!.Flags & MetaDataFlags.ExtraTransformEvents) != 0)
        {
#if DEBUG
            var childCount = ent.Comp1.ChildCount;
            var oldParent = ent.Comp1.ParentUid;
#endif

            var ev = new GridUidChangedEvent((ent.Owner, ent.Comp1, ent.Comp2), ent.Comp1._gridUid);
            ent.Comp1._gridUid = gridId;
            RaiseLocalEvent(ent, ref ev);

#if DEBUG
            // Lets check content didn't do anything silly with the event.
            DebugTools.AssertEqual(ent.Comp1._gridUid, gridId);
            DebugTools.AssertEqual(ent.Comp1.ChildCount, childCount);
            DebugTools.AssertEqual(ent.Comp1.ParentUid, oldParent);
#endif
        }

        ent.Comp1._gridUid = gridId;

        foreach (var child in ent.Comp1._children)
        {
            SetGridId((child, XformQuery.GetComponent(child), null), gridId);
        }
    }

    #endregion

    #region Local Position

    [Obsolete("use override with EntityUid")]
    public void SetLocalPosition(TransformComponent xform, Vector2 value)
    {
        SetLocalPosition(xform.Owner, value, xform);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public virtual void SetLocalPosition(EntityUid uid, Vector2 value, TransformComponent? xform = null)
        => SetLocalPositionNoLerp(uid, value, xform);


    [Obsolete("use override with EntityUid")]
    public void SetLocalPositionNoLerp(TransformComponent xform, Vector2 value)
        => SetLocalPositionNoLerp(xform.Owner, value, xform);

    public void SetLocalPositionNoLerp(EntityUid uid, Vector2 value, TransformComponent? xform = null)
    {
        if (!XformQuery.Resolve(uid, ref xform))
            return;

#pragma warning disable CS0618 // TODO: move LocalRotation/Position manipulation into TransformSystem (don't piggyback off TransformComponent)
        xform.LocalPosition = value;
#pragma warning restore CS0618
    }

    #endregion

    #region Local Rotation

    internal static Angle NormalizeRotation(Angle rotation)
    {
        return rotation.Reduced();
    }

    public void SetLocalRotationNoLerp(EntityUid uid, Angle value, TransformComponent? xform = null)
    {
        if (!XformQuery.Resolve(uid, ref xform))
            return;

#pragma warning disable CS0618 // TODO: move LocalRotation/Position manipulation into TransformSystem (don't piggyback off TransformComponent)
        xform.LocalRotation = value;
#pragma warning restore CS0618
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public virtual void SetLocalRotation(EntityUid uid, Angle value, TransformComponent? xform = null)
        => SetLocalRotationNoLerp(uid, value, xform);

    [Obsolete("use override with EntityUid")]
    public void SetLocalRotation(TransformComponent xform, Angle value)
    {
        SetLocalRotation(xform.Owner, value, xform);
    }

    #endregion

    #region No Local Rotation

    public void SetNoLocalRotation(EntityUid uid, bool value, TransformComponent? xform = null)
    {
        if (!XformQuery.Resolve(uid, ref xform))
            return;

        SetNoLocalRotation((uid, xform), value);
    }

    public void SetNoLocalRotation(Entity<TransformComponent> entity, bool value)
    {
        if (value)
            SetLocalRotation(entity.Owner, Angle.Zero, entity.Comp);

        entity.Comp._noLocalRotation = value;
        DirtyField(entity.Owner, entity.Comp, nameof(TransformComponent.NoLocalRotation));
    }

    #endregion

    #region Coordinates

    public void SetCoordinates(EntityUid uid, EntityCoordinates value)
    {
        SetCoordinates((uid, Transform(uid), MetaData(uid)), value);
    }

    /// <summary>
    ///     This sets the local position and parent of an entity.
    /// </summary>
    /// <param name="rotation">Final local rotation. If not specified, this will attempt to preserve world
    /// rotation.</param>
    /// <param name="unanchor">Whether or not to unanchor the entity before moving. Note that this will still move the
    /// entity even when false. If you set this to false, you need to manually manage the grid lookup changes and ensure
    /// the final position is valid</param>
    public void SetCoordinates(
        Entity<TransformComponent, MetaDataComponent> entity,
        EntityCoordinates value,
        Angle? rotation = null,
        bool unanchor = true,
        TransformComponent? newParent = null,
        TransformComponent? oldParent = null)
    {
        var (uid, xform, meta) = entity;
        // NOTE: This setter must be callable from before initialize.

        if (xform.ParentUid == value.EntityId
            && xform._localPosition.EqualsApprox(value.Position)
            && (rotation == null || MathHelper.CloseTo(rotation.Value.Theta, xform._localRotation.Theta)))
        {
            return;
        }

        if (xform.Anchored && unanchor)
            Unanchor(uid, xform);

        if (value.EntityId != xform.ParentUid && value.EntityId.IsValid())
        {
            if (meta.EntityLifeStage >= EntityLifeStage.Terminating)
            {
                Log.Error($"{ToPrettyString(uid)} is attempting to move while terminating. New parent: {ToPrettyString(value.EntityId)}. Trace: {Environment.StackTrace}");
                return;
            }

            if (TerminatingOrDeleted(value.EntityId))
            {
                Log.Error($"{ToPrettyString(uid)} is attempting to attach itself to a terminating entity {ToPrettyString(value.EntityId)}. Trace: {Environment.StackTrace}");
                return;
            }
        }

        var oldParentUid = xform._parent;
        var oldPosition = xform._localPosition;
        var oldRotation = xform._localRotation;
        var oldMap = xform.MapUid;

        var parentChanged = value.EntityId != oldParentUid;

        if (parentChanged)
        {
            DirtyFields(uid, xform, meta,
                nameof(TransformComponent.LocalPosition),
                nameof(TransformComponent.LocalRotation),
                nameof(TransformComponent.ParentUid));
        }
        else if (rotation != null && !xform.NoLocalRotation)
        {
            DirtyFields(uid, xform, meta,
                nameof(TransformComponent.LocalPosition),
                nameof(TransformComponent.LocalRotation));
        }
        else
        {
            DirtyField(uid, xform, nameof(TransformComponent.LocalPosition), meta);
        }

        // Set new values
        xform.MatricesDirty = true;
        xform._localPosition = value.Position;

        if (rotation != null && !xform.NoLocalRotation)
            xform._localRotation = NormalizeRotation(rotation.Value);

        DebugTools.Assert(!xform.NoLocalRotation || xform.LocalRotation == 0);

        // Perform parent change logic
        if (value.EntityId != xform._parent)
        {
            if (value.EntityId == uid)
            {
                DetachEntity(uid, xform);
                if (_netMan.IsServer || IsClientSide(uid))
                    QueueDel(uid);
                throw new InvalidOperationException($"Attempted to parent an entity to itself: {ToPrettyString(uid)}");
            }

            if (value.EntityId.IsValid())
            {
                if (!XformQuery.Resolve(value.EntityId, ref newParent, false))
                {
                    DetachEntity(uid, xform);
                    if (_netMan.IsServer || IsClientSide(uid))
                        QueueDel(uid);
                    throw new InvalidOperationException($"Attempted to parent entity {ToPrettyString(uid)} to non-existent entity {value.EntityId}");
                }

                if (newParent.LifeStage >= ComponentLifeStage.Stopping || LifeStage(value.EntityId) >= EntityLifeStage.Terminating)
                {
                    DetachEntity(uid, xform);
                    if (_netMan.IsServer || IsClientSide(uid))
                        QueueDel(uid);
                    throw new InvalidOperationException($"Attempted to re-parent to a terminating object. Entity: {ToPrettyString(uid)}, new parent: {ToPrettyString(value.EntityId)}");
                }

#if DEBUG
                if (_metaQuery.TryGetComponent(value.EntityId, out var newParentMeta) &&
                    (newParentMeta.Flags & MetaDataFlags.Detached) != 0x0 &&
                    (meta.Flags & MetaDataFlags.Detached) == 0x0)
                {
                    DebugTools.Assert(false,
                        $"Attempted to parent an attached entity to a detached entity. Entity: {ToPrettyString(uid, meta)}, new parent: {ToPrettyString(value.EntityId, newParentMeta)}");
                }
#endif

                InitializeMapUid(value.EntityId, newParent);

                // Check for recursive/circular transform hierarchies.
                if (xform.MapUid == newParent.MapUid)
                {
                    var recursiveUid = value.EntityId;
                    var recursiveXform = newParent;
                    while (recursiveXform.ParentUid.IsValid())
                    {
                        if (recursiveXform.ParentUid == uid)
                        {
                            if (!_gameTiming.ApplyingState)
                                throw new InvalidOperationException($"Attempted to parent an entity to one of its descendants! {ToPrettyString(uid)}. new parent: {ToPrettyString(value.EntityId)}");

                            // Client is halfway through applying server state, which can sometimes lead to a temporarily circular transform hierarchy.
                            // E.g., client is holding a foldable bed and predicts dropping & sitting in it -> reset to holding it -> bed is parent of player and vice versa.
                            // Even though its temporary, this can still cause the client to get stuck in infinite loops while applying the game state.
                            // So we will just break the loop by detaching to null and just trusting that the loop wasn't actually a real feature of the server state.
                            Log.Warning($"Encountered circular transform hierarchy while applying state for entity: {ToPrettyString(uid)}. Detaching child to null: {ToPrettyString(recursiveUid)}");
                            DetachEntity(recursiveUid, recursiveXform);
                            break;
                        }

                        recursiveUid = recursiveXform.ParentUid;
                        recursiveXform = XformQuery.GetComponent(recursiveUid);
                    }
                }
            }

            if (xform._parent.IsValid())
                XformQuery.Resolve(xform._parent, ref oldParent);

            oldParent?.RemoveChild(uid);
            newParent?.AddChild(uid);

            xform._parent = value.EntityId;

            if (newParent != null)
            {
                // TODO PERF
                // if both map & grid id change, we should simultaneously update both.

                ChangeMapId(entity, newParent.MapID);

                if (!xform._gridInitialized)
                    InitializeGridUid(uid, xform);
                else
                {
                    if (!newParent._gridInitialized)
                        InitializeGridUid(value.EntityId, newParent);
                    SetGridId(entity!, newParent.GridUid);
                }
            }
            else
            {
                // TODO PERF
                // if both map & grid id change, we should simultaneously update both.

                ChangeMapId(entity, MapId.Nullspace);
                if (!xform._gridInitialized)
                    InitializeGridUid(uid, xform);
                else
                    SetGridId(entity!, null);
            }

            if (xform.Initialized)
            {
                // preserve world rotation
                if (rotation == null && oldParent != null && newParent != null && !xform.NoLocalRotation)
                    xform._localRotation = NormalizeRotation(xform._localRotation + GetWorldRotation(oldParent) - GetWorldRotation(newParent));

                DebugTools.Assert(!xform.NoLocalRotation || xform.LocalRotation == 0);
            }
        }

        if (!xform.Initialized)
            return;

#if DEBUG
        // If an entity is parented to the map, its grid uid should be null (unless it is itself a grid or we have a map-grid)
        if (xform.ParentUid == xform.MapUid)
            DebugTools.Assert(xform.GridUid == null || xform.GridUid == uid || xform.GridUid == xform.MapUid);
#endif
        // No need to check for grid traversal since we've already handled it
        RaiseMoveEvent(entity, oldParentUid, oldPosition, oldRotation, oldMap, checkTraversal: false);
    }

    public void SetCoordinates(
        EntityUid uid,
        TransformComponent xform,
        EntityCoordinates value,
        Angle? rotation = null,
        bool unanchor = true,
        TransformComponent? newParent = null,
        TransformComponent? oldParent = null)
    {
        SetCoordinates((uid, xform, _metaQuery.GetComponent(uid)), value, rotation, unanchor, newParent, oldParent);
    }

    private void ChangeMapId(Entity<TransformComponent, MetaDataComponent> ent, MapId newMapId)
    {
        if (newMapId == ent.Comp1.MapID)
            return;

        EntityUid? newUid = newMapId == MapId.Nullspace ? null : _map.GetMap(newMapId);
        bool? mapPaused = null;

        // Client may be moving entities across maps due to things leaving or entering PVS range.
        // In that case, we don't want to pause or unpause entities.
        if (!_gameTiming.ApplyingState)
        {
            mapPaused = _map.IsPaused(newMapId);
            _metaData.SetEntityPaused(ent.Owner, mapPaused.Value, ent.Comp2);
        }

        ChangeMapIdRecursive(ent, newUid, newMapId, mapPaused);
    }

    private void ChangeMapIdRecursive(
        Entity<TransformComponent, MetaDataComponent> ent,
        EntityUid? newMap,
        MapId newMapId,
        bool? paused)
    {
        // Contained entities stay in their containers on the client when they leave PVS. They need to stay paused until
        // they re-enter, even if their container gets moved to another map in the meantime.
        if (paused is { } p && (ent.Comp2.Flags & MetaDataFlags.Detached) == 0)
        {
            _metaData.SetEntityPaused(ent.Owner, p, ent.Comp2);
        }

        if ((ent.Comp2.Flags & MetaDataFlags.ExtraTransformEvents) != 0)
        {
#if DEBUG
            var childCount = ent.Comp1.ChildCount;
            var oldParent = ent.Comp1.ParentUid;
#endif

            var ev = new MapUidChangedEvent(ent, ent.Comp1.MapUid, ent.Comp1.MapID);
            ent.Comp1.MapUid = newMap;
            ent.Comp1.MapID = newMapId;
            RaiseLocalEvent(ent.Owner, ref ev);

#if DEBUG
            // Lets check content didn't do anything silly with the event.
            DebugTools.AssertEqual(ent.Comp1.MapUid, newMap);
            DebugTools.AssertEqual(ent.Comp1.MapID, newMapId);
            DebugTools.AssertEqual(ent.Comp1.ChildCount, childCount);
            DebugTools.AssertEqual(ent.Comp1.ParentUid, oldParent);
#endif
        }

        ent.Comp1.MapUid = newMap;
        ent.Comp1.MapID = newMapId;

        foreach (var uid in ent.Comp1._children)
        {
            var child = new Entity<TransformComponent, MetaDataComponent>(uid, Transform(uid), MetaData(uid));
            ChangeMapIdRecursive(child, newMap, newMapId, paused);
        }
    }

    #endregion

    #region Parent

    public void ReparentChildren(EntityUid oldUid, EntityUid uid)
    {
        ReparentChildren(oldUid, uid, XformQuery);
    }

    /// <summary>
    /// Re-parents all of the oldUid's children to the new entity.
    /// </summary>
    public void ReparentChildren(EntityUid oldUid, EntityUid uid, EntityQuery<TransformComponent> xformQuery)
    {
        if (oldUid == uid)
        {
            Log.Error($"Tried to reparent entities from the same entity, {ToPrettyString(oldUid)}");
            return;
        }

        var oldXform = xformQuery.GetComponent(oldUid);
        var xform = xformQuery.GetComponent(uid);

        foreach (var child in oldXform._children.ToArray())
        {
            SetParent(child, xformQuery.GetComponent(child), uid, xformQuery, xform);
        }

        DebugTools.Assert(oldXform.ChildCount == 0);
    }

    public TransformComponent? GetParent(EntityUid uid)
    {
        return GetParent(XformQuery.GetComponent(uid));
    }

    public TransformComponent? GetParent(TransformComponent xform)
    {
        if (!xform.ParentUid.IsValid())
            return null;
        return XformQuery.GetComponent(xform.ParentUid);
    }

    public EntityUid GetParentUid(EntityUid uid)
    {
        return XformQuery.GetComponent(uid).ParentUid;
    }

    public void SetParent(EntityUid uid, EntityUid parent)
    {
        SetParent(uid, XformQuery.GetComponent(uid), parent, XformQuery);
    }

    public void SetParent(EntityUid uid, TransformComponent xform, EntityUid parent, TransformComponent? parentXform = null)
    {
        SetParent(uid, xform, parent, XformQuery, parentXform);
    }

    public void SetParent(EntityUid uid, TransformComponent xform, EntityUid parent, EntityQuery<TransformComponent> xformQuery, TransformComponent? parentXform = null)
    {
        DebugTools.AssertOwner(uid, xform);
        if (xform.ParentUid == parent)
            return;

        if (!parent.IsValid())
        {
            DetachEntity(uid, xform);
            return;
        }

        if (!xformQuery.Resolve(parent, ref parentXform))
            return;

        var (_, parRot, parInvMatrix) = GetWorldPositionRotationInvMatrix(parentXform, xformQuery);
        var (pos, rot) = GetWorldPositionRotation(xform, xformQuery);
        var newPos = Vector2.Transform(pos, parInvMatrix);
        var newRot = rot - parRot;

        SetCoordinates(uid, xform, new EntityCoordinates(parent, newPos), newRot, newParent: parentXform);
    }

    #endregion

    #region States
    public virtual void ActivateLerp(EntityUid uid, TransformComponent xform) { }

    internal void OnGetState(EntityUid uid, TransformComponent component, ref ComponentGetState args)
    {
        DebugTools.Assert(!component.ParentUid.IsValid() || (!Deleted(component.ParentUid) && !EntityManager.IsQueuedForDeletion(component.ParentUid)));
        var parent = GetNetEntity(component.ParentUid);

        if (args.FromTick > component.CreationTick)
        {
            var aspects = EntityManager.GetModifiedAspects(component, args.FromTick);

            if (aspects > 0 && aspects < DeltaAspect.Unclassified)
            {
                var state = new TransformComponentDeltaState
                {
                    ChangedFields = aspects,
                };

                if ((aspects & (1UL << TransformLocalPositionIndex)) != 0)
                    state.LocalPosition = component.LocalPosition;

                if ((aspects & (1UL << TransformLocalRotationIndex)) != 0)
                    state.Rotation = component.LocalRotation;

                if ((aspects & (1UL << TransformParentIndex)) != 0)
                    state.ParentID = parent;

                if ((aspects & (1UL << TransformNoLocalRotationIndex)) != 0)
                    state.NoLocalRotation = component.NoLocalRotation;

                if ((aspects & (1UL << TransformAnchoredIndex)) != 0)
                    state.Anchored = component.Anchored;

                args.State = state;
                return;
            }
        }

        args.State = new TransformComponentState(
            component.LocalPosition,
            component.LocalRotation,
            parent,
            component.NoLocalRotation,
            component.Anchored);
    }

    internal void OnHandleState(EntityUid uid, TransformComponent xform, ref ComponentHandleState args)
    {
        if (GetTransformState(xform, args.Current) is { } newState)
        {
            var parent = EnsureEntity<TransformComponent>(newState.ParentID, uid);
            var oldAnchored = xform.Anchored;

            // update actual position data, if required
            if (!xform.LocalPosition.EqualsApprox(newState.LocalPosition)
                || !xform.LocalRotation.EqualsApprox(newState.Rotation)
                || xform.ParentUid != parent)
            {
                // remove from any old grid lookups
                if (xform.Anchored && TryComp(xform.ParentUid, out MapGridComponent? grid))
                {
                    var tileIndices = _map.TileIndicesFor(xform.ParentUid, grid, xform.Coordinates);
                    _map.RemoveFromSnapGridCell(xform.ParentUid, grid, tileIndices, uid);
                }

                // Set anchor state true during the move event unless the entity wasn't and isn't being anchored. This avoids unnecessary entity lookup changes.
                xform._anchored |= newState.Anchored;

                // Update the action position, rotation, and parent (and hence also map, grid, etc).
                SetCoordinates(uid, xform, new EntityCoordinates(parent, newState.LocalPosition), newState.Rotation, unanchor: false);

                xform._anchored = newState.Anchored;

                // Add to any new grid lookups. Normal entity lookups will either have been handled by the move event,
                // or by the following AnchorStateChangedEvent
                if (xform._anchored && xform.Initialized)
                {
                    if (xform.ParentUid == xform.GridUid && TryComp(xform.GridUid, out MapGridComponent? newGrid))
                    {
                        var tileIndices = _map.TileIndicesFor(xform.GridUid.Value, newGrid, xform.Coordinates);
                        _map.AddToSnapGridCell(xform.GridUid.Value, newGrid, tileIndices, uid);
                    }
                    else
                    {
                        DebugTools.Assert("New transform state coordinates are incompatible with anchoring.");
                        xform._anchored = false;
                    }
                }
            }
            else
            {
                SetAnchored((uid, xform), newState.Anchored);
            }

            if (oldAnchored != newState.Anchored && xform.Initialized)
            {
                var ev = new AnchorStateChangedEvent(uid, xform);
                RaiseLocalEvent(uid, ref ev, true);
            }

            xform._noLocalRotation = newState.NoLocalRotation;

            DebugTools.Assert(xform.ParentUid == parent, "Transform state failed to set parent");
            DebugTools.Assert(xform.Anchored == newState.Anchored, "Transform state failed to set anchored");
        }

        HandleNextTransformState(uid, xform, args.Next);
    }

    private TransformComponentState? GetTransformState(TransformComponent xform, IComponentState? state)
    {
        switch (state)
        {
            case TransformComponentState transform:
                return transform;
            case TransformComponentDeltaState delta:
            {
                var parent = GetNetEntity(xform.ParentUid);
                var fullState = new TransformComponentState(
                    xform.LocalPosition,
                    xform.LocalRotation,
                    parent,
                    xform.NoLocalRotation,
                    xform.Anchored);

                return delta.CreateNewFullState(fullState);
            }
            default:
                return null;
        }
    }

    private void HandleNextTransformState(EntityUid uid, TransformComponent xform, IComponentState? state)
    {
        switch (state)
        {
            case TransformComponentState nextTransform:
            {
                if (nextTransform.ParentID != GetNetEntity(xform.ParentUid))
                    return;

                xform.NextPosition = nextTransform.LocalPosition;
                xform.NextRotation = nextTransform.Rotation;
                ActivateLerp(uid, xform);
                break;
            }
            case TransformComponentDeltaState delta:
            {
                if (delta.IsChanged(TransformParentIndex) && delta.ParentID != GetNetEntity(xform.ParentUid))
                    return;

                var activateLerp = false;

                if (delta.IsChanged(TransformLocalPositionIndex))
                {
                    xform.NextPosition = delta.LocalPosition;
                    activateLerp = true;
                }

                if (delta.IsChanged(TransformLocalRotationIndex))
                {
                    xform.NextRotation = delta.Rotation;
                    activateLerp = true;
                }

                if (activateLerp)
                    ActivateLerp(uid, xform);

                break;
            }
        }
    }

    #endregion

    #region World Matrix

    /// <summary>
    /// Given an <see cref="EntityUid"/> U, yields M[U->world], the matrix from U's frame to the world frame.
    /// The matrix stores U's world position and rotation, so it is U's pose in the world.
    /// Applying it to a point or pose measured in U's frame rotates, then shifts it.
    /// Thus, it yields the same point or pose measured in the world.
    /// </summary>
    /// <param name="uid">The entity whose frame the input point or pose is measured in.</param>
    /// <returns>A rotate-then-shift pose matrix from the entity to the world.</returns>
    [Pure]
    public Matrix3x2 GetWorldMatrix(EntityUid uid)
    {
        return GetWorldMatrix(XformQuery.GetComponent(uid), XformQuery);
    }

    // Temporary until it's moved here
    [Pure]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Matrix3x2 GetWorldMatrix(TransformComponent component)
    {
        return GetWorldMatrix(component, XformQuery);
    }

    [Pure]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Matrix3x2 GetWorldMatrix(EntityUid uid, EntityQuery<TransformComponent> xformQuery)
    {
        return GetWorldMatrix(xformQuery.GetComponent(uid), xformQuery);
    }

    [Pure]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Matrix3x2 GetWorldMatrix(TransformComponent component, EntityQuery<TransformComponent> xformQuery)
    {
        var (pos, rot) = GetWorldPositionRotation(component, xformQuery);
        return Matrix3Helpers.CreateTransform(pos, rot);
    }

    #endregion

    #region World Position

    [Pure]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Vector2 GetWorldPosition(EntityUid uid)
    {
        return GetWorldPosition(XformQuery.GetComponent(uid));
    }

    // Temporary until it's moved here
    [Pure]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Vector2 GetWorldPosition(TransformComponent component)
    {
        Vector2 pos = component._localPosition;

        while (component.ParentUid != component.MapUid && component.ParentUid.IsValid())
        {
            component = XformQuery.GetComponent(component.ParentUid);
            pos = component._localRotation.RotateVec(pos) + component._localPosition;
        }

        return pos;
    }

    [Pure]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Vector2 GetWorldPosition(EntityUid uid, EntityQuery<TransformComponent> xformQuery)
    {
        return GetWorldPosition(xformQuery.GetComponent(uid));
    }

    [Pure]
    public Vector2 GetWorldPosition(TransformComponent component, EntityQuery<TransformComponent> xformQuery)
    {
        return GetWorldPosition(component);
    }

    [Pure]
    public MapCoordinates GetMapCoordinates(EntityUid entity, TransformComponent? xform = null)
    {
        if (!XformQuery.Resolve(entity, ref xform))
            return MapCoordinates.Nullspace;

        return GetMapCoordinates(xform);
    }

    [Pure]
    public MapCoordinates GetMapCoordinates(TransformComponent xform)
    {
        return new MapCoordinates(GetWorldPosition(xform), xform.MapID);
    }

    [Pure]
    public MapCoordinates GetMapCoordinates(Entity<TransformComponent> entity)
    {
        return GetMapCoordinates(entity.Comp);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetMapCoordinates(EntityUid entity, MapCoordinates coordinates)
    {
        var xform = XformQuery.GetComponent(entity);
        SetMapCoordinates((entity, xform), coordinates);
    }

    public void SetMapCoordinates(Entity<TransformComponent> entity, MapCoordinates coordinates)
    {
        var mapUid = _map.GetMap(coordinates.MapId);
        if (!_gridQuery.HasComponent(entity) &&
            _map.TryFindGridAt(mapUid, coordinates.Position, out var targetGrid, out _))
        {
            var invWorldMatrix = GetInvWorldMatrix(targetGrid);
            SetCoordinates((entity.Owner, entity.Comp, MetaData(entity.Owner)), new EntityCoordinates(targetGrid, Vector2.Transform(coordinates.Position, invWorldMatrix)));
        }
        else
        {
            SetCoordinates((entity.Owner, entity.Comp, MetaData(entity.Owner)), new EntityCoordinates(mapUid, coordinates.Position));
        }
    }

    [Pure]
    public (Vector2 WorldPosition, Angle WorldRotation) GetWorldPositionRotation(EntityUid uid)
    {
        return GetWorldPositionRotation(XformQuery.GetComponent(uid));
    }

    [Pure]
    public (Vector2 WorldPosition, Angle WorldRotation) GetWorldPositionRotation(TransformComponent component)
    {
        Vector2 pos = component._localPosition;
        Angle angle = component._localRotation;

        while (component.ParentUid != component.MapUid && component.ParentUid.IsValid())
        {
            component = XformQuery.GetComponent(component.ParentUid);
            pos = component._localRotation.RotateVec(pos) + component._localPosition;
            angle += component._localRotation;
        }

        return (pos, angle);
    }

    [Pure]
    public (Vector2 WorldPosition, Angle WorldRotation) GetWorldPositionRotation(TransformComponent component, EntityQuery<TransformComponent> xformQuery)
    {
        return GetWorldPositionRotation(component);
    }

    [Obsolete("Use variant without entity query")]
    public (Vector2 Position, Angle Rotation) GetRelativePositionRotation(
        TransformComponent component,
        EntityUid relative,
        EntityQuery<TransformComponent> query)
    {
        return GetRelativePositionRotation(component, relative);
    }

    /// <summary>
    ///     Returns the position and rotation relative to some entity higher up in the component's transform hierarchy.
    /// </summary>
    /// <returns></returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public (Vector2 Position, Angle Rotation) GetRelativePositionRotation(
        TransformComponent component,
        EntityUid relative)
    {
        var rot = component._localRotation;
        var pos = component._localPosition;
        var xform = component;
        while (xform.ParentUid != relative)
        {
            if (xform.ParentUid.IsValid() && TryComp(xform.ParentUid, out xform))
            {
                rot += xform._localRotation;
                pos = xform._localRotation.RotateVec(pos) + xform._localPosition;
                continue;
            }

            // Entity was not actually in the transform hierarchy. This is probably a sign that something is wrong, or that the function is being misused.
            Log.Warning($"Target entity ({ToPrettyString(relative)}) not in transform hierarchy while calling {nameof(GetRelativePositionRotation)}.");
            var relXform = Transform(relative);
            pos = Vector2.Transform(pos, GetInvWorldMatrix(relXform));
            rot = rot - GetWorldRotation(relXform);
            break;
        }

        return (pos, rot);
    }

    [Obsolete("Use variant without entity query")]
    public Vector2 GetRelativePosition(
        TransformComponent component,
        EntityUid relative,
        EntityQuery<TransformComponent> query)
    {
        return GetRelativePosition(component, relative);
    }

    /// <summary>
    ///     Returns the position and rotation relative to some entity higher up in the component's transform hierarchy.
    /// </summary>
    /// <returns></returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Vector2 GetRelativePosition(TransformComponent component, EntityUid relative)
    {
        var pos = component._localPosition;
        var xform = component;
        while (xform.ParentUid != relative)
        {
            if (xform.ParentUid.IsValid() && TryComp(xform.ParentUid, out xform))
            {
                pos = xform._localRotation.RotateVec(pos) + xform._localPosition;
                continue;
            }

            // Entity was not actually in the transform hierarchy. This is probably a sign that something is wrong, or that the function is being misused.
            Log.Warning($"Target entity ({ToPrettyString(relative)}) not in transform hierarchy while calling {nameof(GetRelativePositionRotation)}.");
            var relXform = Transform(relative);
            pos = Vector2.Transform(pos, GetInvWorldMatrix(relXform));
            break;
        }

        return pos;
    }

    /// <summary>
    ///     Returns the matrix that transforms from the component's frame into the frame of some entity higher up in
    ///     its transform hierarchy.
    /// </summary>
    [Pure]
    public Matrix3x2 GetRelativeMatrix(TransformComponent component, EntityUid relative)
    {
        var matrix = component.LocalMatrix;
        var xform = component;
        while (xform.ParentUid != relative)
        {
            if (xform.ParentUid.IsValid() && XformQuery.TryComp(xform.ParentUid, out xform))
            {
                matrix = Matrix3x2.Multiply(matrix, xform.LocalMatrix);
                continue;
            }

            Log.Warning($"Target entity ({ToPrettyString(relative)}) not in transform hierarchy while calling {nameof(GetRelativeMatrix)}.");
            return Matrix3x2.Multiply(GetWorldMatrix(component), GetInvWorldMatrix(relative));
        }

        return matrix;
    }

    /// <summary>
    ///     Gets the world matrix of a component when the world matrix of some entity higher up in its transform
    ///     hierarchy is already known, e.g. when iterating many entities on the same grid.
    ///     Only walks up to <paramref name="relative"/> instead of the whole hierarchy.
    /// </summary>
    [Pure]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Matrix3x2 GetWorldMatrix(TransformComponent component, EntityUid relative, in Matrix3x2 relativeWorldMatrix)
    {
        return Matrix3x2.Multiply(GetRelativeMatrix(component, relative), relativeWorldMatrix);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetWorldPosition(EntityUid uid, Vector2 worldPos)
    {
        var xform = XformQuery.GetComponent(uid);
        SetWorldPosition((uid, xform), worldPos);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [Obsolete("Use overload that takes Entity<T> instead")]
    public void SetWorldPosition(TransformComponent component, Vector2 worldPos)
    {
        SetWorldPosition((component.Owner, component), worldPos);
    }

    /// <summary>
    /// Sets the position of the entity in world-terms to the specified position.
    /// May also de-parent the entity.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetWorldPosition(Entity<TransformComponent> entity, Vector2 worldPos)
    {
        SetWorldPositionRotationInternal(entity.Owner, worldPos, null, entity.Comp);
    }

    #endregion

    #region World Rotation

    [Pure]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Angle GetWorldRotation(EntityUid uid)
    {
        return GetWorldRotation(XformQuery.GetComponent(uid), XformQuery);
    }

    // Temporary until it's moved here
    [Pure]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Angle GetWorldRotation(TransformComponent component)
    {
        return GetWorldRotation(component, XformQuery);
    }

    [Pure]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Angle GetWorldRotation(EntityUid uid, EntityQuery<TransformComponent> xformQuery)
    {
        return GetWorldRotation(xformQuery.GetComponent(uid), xformQuery);
    }

    [Pure]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Angle GetWorldRotation(TransformComponent component, EntityQuery<TransformComponent> xformQuery)
    {
        Angle rotation = component._localRotation;

        while (component.ParentUid != component.MapUid && component.ParentUid.IsValid())
        {
            component = xformQuery.GetComponent(component.ParentUid);
            rotation += component._localRotation;
        }

        return rotation;
    }

    public void SetWorldRotationNoLerp(Entity<TransformComponent?> entity, Angle angle)
    {
        if (!XformQuery.Resolve(entity.Owner, ref entity.Comp))
            return;

        var current = GetWorldRotation(entity.Comp);
        var diff = angle - current;
        SetLocalRotationNoLerp(entity, entity.Comp.LocalRotation + diff);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetWorldRotation(EntityUid uid, Angle angle)
    {
        var component = Transform(uid);
        SetWorldRotation(component, angle);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetWorldRotation(TransformComponent component, Angle angle)
    {
        var current = GetWorldRotation(component);
        var diff = angle - current;
        SetLocalRotation(component, component.LocalRotation + diff);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetWorldRotation(EntityUid uid, Angle angle, EntityQuery<TransformComponent> xformQuery)
    {
        SetWorldRotation(xformQuery.GetComponent(uid), angle, xformQuery);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetWorldRotation(TransformComponent component, Angle angle, EntityQuery<TransformComponent> xformQuery)
    {
        var current = GetWorldRotation(component, xformQuery);
        var diff = angle - current;
        SetLocalRotation(component, component.LocalRotation + diff);
    }

    #endregion

    #region Set Position+Rotation

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetWorldPositionRotation(EntityUid uid, Vector2 worldPos, Angle worldRot, TransformComponent? component = null)
    {
        SetWorldPositionRotationInternal(uid, worldPos, worldRot, component);
    }

    private void SetWorldPositionRotationInternal(EntityUid uid, Vector2 worldPos, Angle? worldRot = null, TransformComponent? component = null)
    {
        if (!XformQuery.Resolve(uid, ref component))
            return;

        // If no worldRot supplied then default the new rotation to 0.

        if (!component._parent.IsValid() || component.MapUid == null)
        {
            DebugTools.Assert("Parent is invalid while attempting to set WorldPosition - did you try to move root node?");
            return;
        }

        if (component.GridUid != uid && _map.TryFindGridAt(component.MapUid.Value, worldPos, out var targetGrid, out _))
        {
            var targetGridXform = XformQuery.GetComponent(targetGrid);
            var invLocalMatrix = targetGridXform.InvLocalMatrix;
            var gridRot = targetGridXform.LocalRotation;
            var localRot = worldRot - gridRot;
            SetCoordinates(uid, component, new EntityCoordinates(targetGrid, Vector2.Transform(worldPos, invLocalMatrix)), rotation: localRot);
        }
        else
        {
            SetCoordinates(uid, component, new EntityCoordinates(component.MapUid.Value, worldPos), rotation: worldRot);
        }
    }

    [Obsolete("Use override with EntityUid")]
    public void SetLocalPositionRotation(TransformComponent xform, Vector2 pos, Angle rot)
        => SetLocalPositionRotation(xform.Owner, pos, rot, xform);

    /// <summary>
    ///     Simultaneously set the position and rotation. This is better than setting individually, as it reduces the number of move events and matrix rebuilding operations.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public virtual void SetLocalPositionRotation(EntityUid uid, Vector2 pos, Angle rot, TransformComponent? xform = null)
    {
        if (!XformQuery.Resolve(uid, ref xform))
            return;

        if (!xform._parent.IsValid())
        {
            DebugTools.Assert("Parent is invalid while attempting to set WorldPosition - did you try to move root node?");
            return;
        }

        if (xform._localPosition.EqualsApprox(pos) && xform.LocalRotation.EqualsApprox(rot))
            return;

        var oldParent = xform._parent;
        var oldPosition = xform._localPosition;
        var oldRotation = xform.LocalRotation;

        if (!xform.Anchored)
            xform._localPosition = pos;

        if (!xform.NoLocalRotation)
            xform._localRotation = NormalizeRotation(rot);

        DebugTools.Assert(!xform.NoLocalRotation || xform.LocalRotation == 0);

        var meta = MetaData(uid);
        DirtyFields(uid, xform, meta,
            nameof(TransformComponent.LocalPosition),
            nameof(TransformComponent.LocalRotation));
        xform.MatricesDirty = true;

        if (!xform.Initialized)
            return;

        RaiseMoveEvent(
            (uid, xform, meta),
            oldParent,
            oldPosition,
            oldRotation,
            xform.MapUid,
            checkTraversal: !oldPosition.Equals(pos));
    }

    #endregion

    #region Inverse World Matrix

    [Pure]
    public Matrix3x2 GetInvWorldMatrix(EntityUid uid)
    {
        return GetInvWorldMatrix(XformQuery.GetComponent(uid), XformQuery);
    }

    [Pure]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Matrix3x2 GetInvWorldMatrix(TransformComponent component)
    {
        return GetInvWorldMatrix(component, XformQuery);
    }

    [Pure]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Matrix3x2 GetInvWorldMatrix(EntityUid uid, EntityQuery<TransformComponent> xformQuery)
    {
        return GetInvWorldMatrix(xformQuery.GetComponent(uid), xformQuery);
    }

    [Pure]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Matrix3x2 GetInvWorldMatrix(TransformComponent component, EntityQuery<TransformComponent> xformQuery)
    {
        var (pos, rot) = GetWorldPositionRotation(component, xformQuery);
        return Matrix3Helpers.CreateInverseTransform(pos, rot);
    }

    #endregion

    #region GetWorldPositionRotationMatrix
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public (Vector2 WorldPosition, Angle WorldRotation, Matrix3x2 WorldMatrix)
        GetWorldPositionRotationMatrix(EntityUid uid)
    {
        return GetWorldPositionRotationMatrix(XformQuery.GetComponent(uid), XformQuery);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public (Vector2 WorldPosition, Angle WorldRotation, Matrix3x2 WorldMatrix)
        GetWorldPositionRotationMatrix(TransformComponent xform)
    {
        return GetWorldPositionRotationMatrix(xform, XformQuery);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public (Vector2 WorldPosition, Angle WorldRotation, Matrix3x2 WorldMatrix)
        GetWorldPositionRotationMatrix(EntityUid uid, EntityQuery<TransformComponent> xforms)
    {
        return GetWorldPositionRotationMatrix(xforms.GetComponent(uid), xforms);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public (Vector2 WorldPosition, Angle WorldRotation, Matrix3x2 WorldMatrix)
        GetWorldPositionRotationMatrix(TransformComponent component, EntityQuery<TransformComponent> xforms)
    {
        var (pos, rot) = GetWorldPositionRotation(component, xforms);
        return (pos, rot, Matrix3Helpers.CreateTransform(pos, rot));
    }
    #endregion

    #region GetWorldPositionRotationInvMatrix

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public (Vector2 WorldPosition, Angle WorldRotation, Matrix3x2 InvWorldMatrix) GetWorldPositionRotationInvMatrix(EntityUid uid)
    {
        return GetWorldPositionRotationInvMatrix(XformQuery.GetComponent(uid));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public (Vector2 WorldPosition, Angle WorldRotation, Matrix3x2 InvWorldMatrix) GetWorldPositionRotationInvMatrix(TransformComponent xform)
    {
        return GetWorldPositionRotationInvMatrix(xform, XformQuery);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public (Vector2 WorldPosition, Angle WorldRotation, Matrix3x2 InvWorldMatrix) GetWorldPositionRotationInvMatrix(EntityUid uid, EntityQuery<TransformComponent> xforms)
    {
        return GetWorldPositionRotationInvMatrix(xforms.GetComponent(uid), xforms);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public (Vector2 WorldPosition, Angle WorldRotation, Matrix3x2 InvWorldMatrix) GetWorldPositionRotationInvMatrix(TransformComponent component, EntityQuery<TransformComponent> xforms)
    {
        var (pos, rot) = GetWorldPositionRotation(component, xforms);
        return (pos, rot, Matrix3Helpers.CreateInverseTransform(pos, rot));
    }

    #endregion

    #region GetWorldPositionRotationMatrixWithInv

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public (Vector2 WorldPosition, Angle WorldRotation, Matrix3x2 WorldMatrix, Matrix3x2 InvWorldMatrix)
        GetWorldPositionRotationMatrixWithInv(EntityUid uid)
    {
        return GetWorldPositionRotationMatrixWithInv(XformQuery.GetComponent(uid), XformQuery);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public (Vector2 WorldPosition, Angle WorldRotation, Matrix3x2 WorldMatrix, Matrix3x2 InvWorldMatrix)
        GetWorldPositionRotationMatrixWithInv(TransformComponent xform)
    {
        return GetWorldPositionRotationMatrixWithInv(xform, XformQuery);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public (Vector2 WorldPosition, Angle WorldRotation, Matrix3x2 WorldMatrix, Matrix3x2 InvWorldMatrix)
        GetWorldPositionRotationMatrixWithInv(EntityUid uid, EntityQuery<TransformComponent> xforms)
    {
        return GetWorldPositionRotationMatrixWithInv(xforms.GetComponent(uid), xforms);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public (Vector2 WorldPosition, Angle WorldRotation, Matrix3x2 WorldMatrix, Matrix3x2 InvWorldMatrix)
        GetWorldPositionRotationMatrixWithInv(TransformComponent component, EntityQuery<TransformComponent> xforms)
    {
        var (pos, rot) = GetWorldPositionRotation(component, xforms);
        return (pos, rot, Matrix3Helpers.CreateTransform(pos, rot), Matrix3Helpers.CreateInverseTransform(pos, rot));
    }

    #endregion

    #region AttachToGridOrMap
    /// <summary>
    /// Attempts to re-parent the given entity to the grid or map that the entity is on.
    /// If no valid map or grid is found, this will detach the entity to null-space and queue it for deletion.
    /// </summary>
    public void AttachToGridOrMap(EntityUid uid, TransformComponent? xform = null)
    {
        // TODO make this log an error?
        // SetCoordinates already does this when trying to move entities mid-deletion.
        if (TerminatingOrDeleted(uid))
            return;

        if (!XformQuery.Resolve(uid, ref xform, false))
            return;

        if (!xform.ParentUid.IsValid())
            return;

        if (xform.ParentUid == xform.GridUid)
            return;

        if (!TryGetMapOrGridCoordinates(uid, out var coordinates, xform))
        {
            if (!_mapQuery.HasComp(uid))
                Log.Warning($"Failed to attach entity to map or grid. Entity: ({ToPrettyString(uid)}). Trace: {Environment.StackTrace}");

            DetachEntity(uid, xform);
            return;
        }

        if (coordinates.Value.EntityId == xform.ParentUid || coordinates.Value.EntityId == uid)
            return;

        SetCoordinates(uid, xform, coordinates.Value);
    }

    /// <summary>
    /// Attempts to get the current coordinates of the provided entity, relative to either a grid currently at that location, or the map.
    /// </summary>
    /// <remarks>
    /// This will not return coordinates if the map or grid are currently being deleted.
    /// </remarks>
    /// <param name="uid">The entity to get the coordinates of.</param>
    /// <param name="coordinates">The returned coordinates on the grid or map.</param>
    /// <param name="xform">The transform component of the <paramref name="uid"/>.</param>
    /// <returns>Whether the grid or map coordinates were found and <paramref name="coordinates"/> was set.</returns>
    public bool TryGetMapOrGridCoordinates(
        EntityUid uid,
        [NotNullWhen(true)] out EntityCoordinates? coordinates,
        TransformComponent? xform = null)
    {
        coordinates = null;

        if (!XformQuery.Resolve(uid, ref xform, false))
            return false;

        if (!xform.ParentUid.IsValid())
            return false;

        if (xform.MapUid is not { } map || TerminatingOrDeleted(map))
            return false;

        var oldPos = GetWorldPosition(xform);
        if (_map.TryFindGridAt(map, oldPos, out var gridUid, out _) && !TerminatingOrDeleted(gridUid))
        {
            coordinates = gridUid == xform.ParentUid
                ? new EntityCoordinates(gridUid, xform.LocalPosition)
                : new EntityCoordinates(gridUid, Vector2.Transform(oldPos, GetInvWorldMatrix(gridUid)));
        }
        else
        {
            coordinates = new EntityCoordinates(map, oldPos);
        }

        return true;
    }
    #endregion

    #region State Handling

    [Obsolete("Use DetachEntity")]
    public void DetachParentToNull(EntityUid uid, TransformComponent xform)
        => DetachEntity(uid, xform);

    /// <inheritdoc cref="DetachEntityInternal"/>
    public void DetachEntity(EntityUid uid, TransformComponent? xform = null)
    {
        if (!XformQuery.Resolve(uid, ref xform))
            return;
        XformQuery.TryGetComponent(xform.ParentUid, out var oldXform);
        DetachEntity(uid, xform, MetaData(uid), oldXform);
    }

    /// <inheritdoc cref="DetachEntityInternal"/>
    public void DetachEntity(Entity<TransformComponent?> ent)
    {
        if (!XformQuery.Resolve(ent.Owner, ref ent.Comp))
            return;

        XformQuery.TryGetComponent(ent.Comp.ParentUid, out var oldXform);
        DetachEntity(ent.Owner, ent.Comp, MetaData(ent.Owner), oldXform);
    }

    /// <inheritdoc cref="DetachEntityInternal"/>
    public void DetachEntity(
        EntityUid uid,
        TransformComponent xform,
        MetaDataComponent meta,
        TransformComponent? oldXform,
        bool terminating = false)
    {
#if !EXCEPTION_TOLERANCE
        DetachEntityInternal(uid, xform, meta, oldXform, terminating);
#else
        try
        {
            DetachEntityInternal(uid, xform, meta, oldXform, terminating);
        }
        catch (Exception e)
        {
            Log.Error($"Caught exception while attempting to detach an entity to nullspace. Entity: {ToPrettyString(uid, meta)}. Exception: {e}");
            // TODO detach without content event handling.
        }
#endif
    }

    /// <summary>
    /// Remove an entity from the transform hierarchy and send it to null space
    /// </summary>
    internal void DetachEntityInternal(
        EntityUid uid,
        TransformComponent xform,
        MetaDataComponent meta,
        TransformComponent? oldXform,
        bool terminating = false)
    {
        if (!terminating && meta.EntityLifeStage >= EntityLifeStage.Terminating)
        {
            // Something is attempting to remove the entity from this entity's parent while it is in the process of being deleted.
            Log.Error($"Attempting to detach a terminating entity: {ToPrettyString(uid, meta)}. Trace: {Environment.StackTrace}");
            return;
        }

        var parent = xform._parent;
        if (!parent.IsValid())
        {
            DebugTools.Assert(!xform.Anchored,
                $"Entity is anchored but has no parent? Entity: {ToPrettyString(uid)}");

            DebugTools.Assert((MetaData(uid).Flags & MetaDataFlags.InContainer) == 0x0,
                $"Entity is in a container but has no parent? Entity: {ToPrettyString(uid)}");

            DebugTools.Assert(
                xform.Broadphase == null
                || xform.Broadphase == BroadphaseData.Invalid
                || xform.Broadphase.Value.Uid == uid
                || Deleted(xform.Broadphase.Value.Uid)
                || Terminating(xform.Broadphase.Value.Uid),
                $"Entity has no parent but is on some broadphase? Entity: {ToPrettyString(uid)}. Broadphase: {ToPrettyString(xform.Broadphase!.Value.Uid)}");

            return;
        }

        // Before making any changes to physics or transforms, remove from the current broadphase
        _lookup.RemoveFromEntityTree(uid, xform);

        // Stop any active lerps
        xform.NextPosition = null;
        xform.NextRotation = null;
        xform.LerpParent = EntityUid.Invalid;

        if (xform.Anchored
            && _metaQuery.TryGetComponent(xform.GridUid, out var gridMeta)
            && gridMeta.EntityLifeStage <= EntityLifeStage.MapInitialized)
        {
            var grid = Comp<MapGridComponent>(xform.GridUid.Value);
            var tileIndices = _map.TileIndicesFor(xform.GridUid.Value, grid, xform.Coordinates);
            _map.RemoveFromSnapGridCell(xform.GridUid.Value, grid, tileIndices, uid);
            xform._anchored = false;
            var anchorStateChangedEvent = new AnchorStateChangedEvent(uid, xform, true);
            RaiseLocalEvent(uid, ref anchorStateChangedEvent, true);
        }

        SetCoordinates((uid, xform, meta), default, Angle.Zero, oldParent: oldXform);

        DebugTools.Assert((meta.Flags & MetaDataFlags.InContainer) == 0x0,
            $"Entity is in a container after having been detached to null-space? Entity: {ToPrettyString(uid)}");
    }

    #endregion

    private void OnGridAdd(EntityUid uid, TransformComponent component, GridAddEvent args)
    {
        // Added to existing map so need to update all children too.
        var meta = MetaData(uid);
        if (meta.EntityLifeStage > EntityLifeStage.Initialized)
        {
            SetGridId((uid, component, meta), uid);
            return;
        }

        component._gridInitialized = true;
        component._gridUid = uid;
    }

    /// <summary>
    /// Attempts to drop an entity onto the map or grid next to another entity. If the target entity is in a container,
    /// this will attempt to insert that entity into the same container. Otherwise it will attach the entity to the
    /// grid or map at the same world-position as the target entity.
    /// </summary>
    /// <param name="forceRemoval">Whether to bypass normal removal checks (forcing the entity out of current container, if it's inside one)</param>
    public void DropNextTo(Entity<TransformComponent?> entity, Entity<TransformComponent?> target, bool forceRemoval = false)
    {
        var xform = entity.Comp;
        if (!XformQuery.Resolve(entity, ref xform))
            return;

        var targetXform = target.Comp;
        if (!XformQuery.Resolve(target, ref targetXform) || !targetXform.ParentUid.IsValid())
        {
            DetachEntity(entity, xform);
            return;
        }

        var coords = targetXform.Coordinates;

        // recursively check for containers.
        var targetUid = target.Owner;
        while (targetXform.ParentUid.IsValid())
        {
            if (_container.IsEntityInContainer(targetUid)
                && _container.TryGetContainingContainer(targetXform.ParentUid, targetUid, out var container)
                && _container.Insert((entity, xform, null, null), container, forceRemoval: forceRemoval))
            {
                return;
            }

            targetUid = targetXform.ParentUid;
            targetXform = XformQuery.GetComponent(targetUid);
        }

        SetCoordinates(entity, xform, coords);
        AttachToGridOrMap(entity, xform);
    }

    /// <summary>
    /// Attempts to place one entity next to another entity. If the target entity is in a container, this will attempt
    /// to insert that entity into the same container. Otherwise it will attach the entity to the same parent.
    /// </summary>
    /// <param name="forceRemoval">Whether to bypass normal removal checks (forcing the entity out of current container, if it's inside one)</param>
    public void PlaceNextTo(Entity<TransformComponent?> entity, Entity<TransformComponent?> target, bool forceRemoval = false)
    {
        var xform = entity.Comp;
        if (!XformQuery.Resolve(entity, ref xform))
            return;

        var targetXform = target.Comp;
        if (!XformQuery.Resolve(target, ref targetXform) || !targetXform.ParentUid.IsValid())
        {
            DetachEntity(entity, xform);
            return;
        }

        if (!_container.IsEntityInContainer(target))
        {
            SetCoordinates(entity, xform, targetXform.Coordinates);
            return;
        }

        var containerComp = Comp<ContainerManagerComponent>(targetXform.ParentUid);
        foreach (var container in containerComp.Containers.Values)
        {
            if (!container.Contains(target))
                continue;

            if (!_container.Insert((entity, xform, null, null), container, forceRemoval:forceRemoval))
                PlaceNextTo((entity, xform), targetXform.ParentUid, forceRemoval: forceRemoval);
        }
    }

    /// <summary>
    /// Swaps the position of two entities, placing them inside of containers when applicable.
    /// </summary>
    /// <returns>Returns if the entities can have their positions swapped. Fails if the entities are parented to one another</returns>
    /// <exception cref="InvalidOperationException"></exception>
    public bool SwapPositions(Entity<TransformComponent?> entity1, Entity<TransformComponent?> entity2)
    {
        if (!XformQuery.Resolve(entity1, ref entity1.Comp) || !XformQuery.Resolve(entity2, ref entity2.Comp))
            return false;

        // save ourselves the hassle and just don't move anything.
        if (entity1 == entity2)
            return true;

        // don't parent things to each other by accident
        if (IsParentOf(entity1.Comp, entity2) || IsParentOf(entity2.Comp, entity1))
            return false;

        MapCoordinates? pos1 = null;
        MapCoordinates? pos2 = null;

        if (_container.TryGetContainingContainer(entity1, out var container1))
            _container.Remove(entity1, container1, force: true);
        else
            pos1 = GetMapCoordinates(entity1.Comp);

        if (_container.TryGetContainingContainer(entity2, out var container2))
            _container.Remove(entity2, container2, force: true);
        else
            pos2 = GetMapCoordinates(entity2.Comp);

        // making sure we don't accidentally place something inside of itself
        if (container1 != null && container1.Owner == entity2.Owner)
            return false;
        if (container2 != null && container2.Owner == entity1.Owner)
            return false;

        if (container2 != null)
        {
            _container.Insert(entity1, container2);
        }
        else if (pos2 != null)
        {
            var mapUid = _map.GetMapOrInvalid(pos2.Value.MapId);

            if (!_gridQuery.HasComponent(entity1) && _map.TryFindGridAt(mapUid, pos2.Value.Position, out var targetGrid, out _))
            {
                var invWorldMatrix = GetInvWorldMatrix(targetGrid);
                SetCoordinates(entity1, new EntityCoordinates(targetGrid, Vector2.Transform(pos2.Value.Position, invWorldMatrix)));
            }
            else
            {
                SetCoordinates(entity1, new EntityCoordinates(mapUid, pos2.Value.Position));
            }
        }
        else
        {
            throw new InvalidOperationException();
        }

        if (container1 != null)
        {
            _container.Insert(entity2, container1);
        }
        else if (pos1 != null)
        {
            var mapUid = _map.GetMapOrInvalid(pos1.Value.MapId);

            if (!_gridQuery.HasComponent(entity1) && _map.TryFindGridAt(mapUid, pos1.Value.Position, out var targetGrid, out _))
            {
                var invWorldMatrix = GetInvWorldMatrix(targetGrid);
                SetCoordinates(entity2, new EntityCoordinates(targetGrid, Vector2.Transform(pos1.Value.Position, invWorldMatrix)));
            }
            else
            {
                SetCoordinates(entity2, new EntityCoordinates(mapUid, pos1.Value.Position));
            }
        }
        else
        {
            throw new InvalidOperationException();
        }

        return true;
    }
}
