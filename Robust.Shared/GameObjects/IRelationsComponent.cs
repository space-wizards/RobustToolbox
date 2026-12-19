namespace Robust.Shared.GameObjects;

/// <summary>
/// An interface for components that have control over Entity Relations.
/// </summary>
public partial interface IRelationsComponent : IComponent
{
    void StartupRelations(EntityUid owner, EntityRelationsSystem relations, EntityManager entMan);

    void ShutdownRelations(EntityUid owner, EntityRelationsSystem relations, EntityManager entMan, bool terminating);
}
