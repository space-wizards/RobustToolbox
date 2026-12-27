using System;
using System.Collections.Generic;
using Robust.Shared.Analyzers;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Robust.Shared.Placement;

public enum PlacementRequestType : byte
{
    PlaceEntities,
    PlaceTiles,
    EraseEntity,
    EraseRect,
}

[ByRefEvent]
public record struct PlacementRequestAttemptEvent(ICommonSession Session, PlacementRequestType Type, int SpawnCount = 1)
{
    public bool Cancelled;

    /// <summary>
    /// The number of entities or tiles that may be placed. When null, all of <see cref="SpawnCount"/> is allowed.
    /// Subscribers may set this to partially allow a request, e.g., for placement rate limiting.
    /// </summary>
    public int? AllowedCount;
}

public abstract partial class SharedPlacementSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private SharedTransformSystem _xformSystem = default!;

    [Dependency] private EntityQuery<MapGridComponent> _gridQuery;
    [Dependency] private EntityQuery<PlacementReplacementComponent> _replacementQuery;

    protected static Tile GetPlacementTile(ITileDefinition tileDef, Direction direction, bool mirrored)
    {
        var rotationMirroring = tileDef.AllowRotationMirror
            ? (byte) (Tile.DirectionToByte(direction) + (mirrored ? 4 : 0))
            : Tile.DirectionToByte(Direction.South);

        return new Tile(tileDef.TileId, rotationMirroring: rotationMirroring);
    }

    /// <returns>The number of allowed spawns. Zero if the request was canceled or fully disallowed.</returns>
    protected int CanRequest(ICommonSession session, PlacementRequestType type, int spawnCount = 1)
    {
        var ev = new PlacementRequestAttemptEvent(session, type, spawnCount);
        RaiseLocalEvent(ref ev);

        if (ev.Cancelled)
            return 0;

        return Math.Clamp(ev.AllowedCount ?? spawnCount, 0, spawnCount);
    }

    protected List<EntityCoordinates> GetValidCoordinates(ICommonSession session, string what, List<NetCoordinates> netCoordinates, int limit = int.MaxValue)
    {
        var result = new List<EntityCoordinates>(Math.Clamp(limit, 0, netCoordinates.Count));

        foreach (var netCoords in netCoordinates)
        {
            if (result.Count >= limit)
                break;

            var coordinates = GetCoordinates(netCoords);

            if (!coordinates.IsValid(EntityManager))
            {
                Log.Warning($"{session} tried to place {what} at invalid coordinate {coordinates}");
                continue;
            }

            result.Add(coordinates);
        }

        return result;
    }

    [EventSubscription]
    private void OnPlaceEntities(RequestPlaceEntitiesEvent msg, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;

        var allowed = CanRequest(session, PlacementRequestType.PlaceEntities, msg.Coordinates.Count);

        if (allowed <= 0)
            return;

        // Don't have an entity, don't get to place.
        if (session.AttachedEntity == null)
            return;

        if (!ProtoMan.TryIndex<EntityPrototype>(msg.Prototype, out var prototype))
        {
            Log.Warning($"{session} tried to place unknown prototype {msg.Prototype}");
            return;
        }

        //TODO: Distance check, so you can't place things off of screen.
        var coordinates = GetValidCoordinates(session, msg.Prototype, msg.Coordinates, allowed);

        if (coordinates.Count == 0)
            return;

        // Replace existing entities if relevant.
        if (msg.Replacement && prototype.TryGetComponent<PlacementReplacementComponent>(out var replacement, Factory))
        {
            var erased = new List<PlacementEntityChange>();
            var seen = new HashSet<EntityUid>();

            foreach (var coords in coordinates)
            {
                if (_xformSystem.GetGrid(coords) is not { } gridUid || !_gridQuery.TryComp(gridUid, out var grid))
                    continue;

                var anchored = _maps.GetAnchoredEntitiesEnumerator(gridUid, grid, _maps.LocalToTile(gridUid, grid, coords));

                while (anchored.MoveNext(out var ent))
                {
                    if (!_replacementQuery.TryComp(ent, out var repl) ||
                        repl.Key != replacement.Key ||
                        !seen.Add(ent.Value))
                    {
                        continue;
                    }

                    erased.Add(new PlacementEntityChange(ent.Value, coords));
                }
            }

            EraseEntities(erased, session);
        }

        var created = new List<PlacementEntityChange>(coordinates.Count);
        var rotation = msg.Direction.ToAngle();

        foreach (var coords in coordinates)
        {
            var ent = PredictedSpawnAttachedTo(msg.Prototype, coords, rotation: rotation);
            created.Add(new PlacementEntityChange(ent, coords));
        }

        if (_timing.IsFirstTimePredicted)
            RaiseLocalEvent(new PlacementEntityEvent(created, PlacementEventAction.Create, session.UserId));
    }

    protected void EraseEntities(List<PlacementEntityChange> entities, ICommonSession session)
    {
        if (entities.Count == 0)
            return;

        if (_timing.IsFirstTimePredicted)
            RaiseLocalEvent(new PlacementEntityEvent(entities, PlacementEventAction.Erase, session.UserId));

        foreach (var (ent, _) in entities)
        {
            if (!TerminatingOrDeleted(ent))
                Del(ent);
        }
    }
}
