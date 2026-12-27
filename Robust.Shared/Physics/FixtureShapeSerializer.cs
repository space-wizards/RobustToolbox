using Robust.Shared.IoC;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Dynamics;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Validation;
using Robust.Shared.Serialization.TypeSerializers.Interfaces;

namespace Robust.Shared.Physics;

/// <summary>
/// Just quietly converts <see cref="PhysShapeAabb"/> into <see cref="PolygonShape"/>.
/// </summary>
public sealed class FixtureShapeSerializer : ITypeReader<IPhysShape, MappingDataNode>, ITypeCopyCreator<IPhysShape>
{
    public ValidationNode Validate(
        ISerializationManager serializationManager,
        MappingDataNode node,
        IDependencyCollection dependencies,
        ISerializationContext? context = null)
    {
        return serializationManager.ValidateNode<IPhysShape>(node, context);
    }

    public IPhysShape Read(
        ISerializationManager serializationManager,
        MappingDataNode node,
        IDependencyCollection dependencies,
        SerializationHookContext hookCtx,
        ISerializationContext? context = null,
        ISerializationManager.InstantiationDelegate<IPhysShape>? instanceProvider = null)
    {
        // Obv do it on read so we pay the cost once and then for every spawn it just copies the poly directly.
        var shape = serializationManager.Read<IPhysShape>(node, hookCtx, context, notNullableOverride: true);
        return Fixture.ConvertAabb(shape);
    }

    public IPhysShape CreateCopy(
        ISerializationManager serializationManager,
        IPhysShape source,
        IDependencyCollection dependencies,
        SerializationHookContext hookCtx,
        ISerializationContext? context = null)
    {
        if (source is PolygonShape polygon)
            return new PolygonShape(polygon);

        return serializationManager.CreateCopy(source, hookCtx, context, notNullableOverride: true);
    }
}
