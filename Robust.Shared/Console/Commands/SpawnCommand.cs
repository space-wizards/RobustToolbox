using System.Globalization;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Placement;

namespace Robust.Shared.Console.Commands;

public sealed partial class SpawnCommand : LocalizedCommands
{
    [Dependency] private IEntityManager _entityManager = default!;

    public override string Command => "spawn";
    public override bool RequireServerOrSingleplayer => true;

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length is < 1 or > 3)
        {
            shell.WriteError("Incorrect number of arguments. " + Help);
        }

        var pAE = shell.Player?.AttachedEntity ?? EntityUid.Invalid;

        PlacementEntityChange? placed = null;

        if (args.Length == 1 && pAE != EntityUid.Invalid)
        {
            var entityCoordinates = _entityManager.GetComponent<TransformComponent>(pAE).Coordinates;
            var createdEntity = _entityManager.SpawnAttachedTo(args[0], entityCoordinates);
            placed = new PlacementEntityChange(createdEntity, entityCoordinates);
        }
        else if (args.Length == 2)
        {
            var uidNet = NetEntity.Parse(args[1]);
            var entityCoordinates = _entityManager.GetComponent<TransformComponent>(_entityManager.GetEntity(uidNet)).Coordinates;
            var createdEntity = _entityManager.SpawnAttachedTo(args[0], entityCoordinates);
            placed = new PlacementEntityChange(createdEntity, entityCoordinates);
        }
        else if (pAE != EntityUid.Invalid)
        {
            var coords = new MapCoordinates(
                float.Parse(args[1], CultureInfo.InvariantCulture),
                float.Parse(args[2], CultureInfo.InvariantCulture),
                _entityManager.GetComponent<TransformComponent>(pAE).MapID);

            var createdEntity = _entityManager.Spawn(args[0], coords);
            placed = new PlacementEntityChange(createdEntity, _entityManager.GetComponent<TransformComponent>(createdEntity).Coordinates);
        }

        if (placed != null)
        {
            var placementEv = new PlacementEntityEvent([placed.Value], PlacementEventAction.Create, shell.Player?.UserId);
            _entityManager.EventBus.RaiseEvent(EventSource.Local, placementEv);
        }
    }
}
