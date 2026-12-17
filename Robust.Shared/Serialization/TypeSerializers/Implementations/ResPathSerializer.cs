using System;
using System.Linq;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Manager.Attributes;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Validation;
using Robust.Shared.Serialization.Markdown.Value;
using Robust.Shared.Serialization.TypeSerializers.Interfaces;
using Robust.Shared.Utility;

namespace Robust.Shared.Serialization.TypeSerializers.Implementations;

[TypeSerializer]
public sealed partial class ResPathSerializer : ITypeSerializer<ResPath, ValueDataNode>, ITypeCopyCreator<ResPath>
{
    [Dependency] private IResourceManager _resMan = default!;

    public static string? GetFormatError(string path)
    {
        if (!ResPath.IsValidPath(path))
            return $"Path contains backslashes, use '/' instead. ({path})";

        if (path.Contains("//"))
            return $"Path contains an empty segment ('//'). ({path})";

        foreach (var segment in path.Split(ResPath.Separator))
        {
            if (segment is "." or "..")
                return $"Path contains a '{segment}' segment. ({path})";
        }

        return null;
    }

    public ValidationNode Validate(ISerializationManager serializationManager, ValueDataNode node,
        IDependencyCollection dependencies, ISerializationContext? context = null)
    {
        if (GetFormatError(node.Value) is { } error)
            return new ErrorNode(node, error);

        var path = new ResPath(node.Value);

        if (path.Extension.Equals("rsi"))
        {
            path /= "meta.json";
        }

        if (!path.CanonPath.Split('/').First().Equals("Textures", StringComparison.InvariantCultureIgnoreCase))
        {
            path = SpriteSpecifierSerializer.TextureRoot / path;
        }

        path = path.ToRootedPath();

        try
        {
            if (node.Value.EndsWith(ResPath.Separator))
            {
                if (_resMan.ContentGetDirectoryEntries(path).Any())
                    return new ValidatedValueNode(node);

                return new ErrorNode(node, $"Folder not found. ({path})");
            }

            if (_resMan.ContentFileExists(path))
                return new ValidatedValueNode(node);

            return new ErrorNode(node, $"File not found. ({path})");
        }
        catch (Exception e)
        {
            return new ErrorNode(node, $"Failed parsing filepath. ({path}) ({e.Message})");
        }
    }

    public ResPath Read(ISerializationManager serializationManager, ValueDataNode node,
        IDependencyCollection dependencies,
        SerializationHookContext hookCtx, ISerializationContext? context = null,
        ISerializationManager.InstantiationDelegate<ResPath>? instanceProvider = null)
    {
        return new ResPath(node.Value);
    }

    public DataNode Write(ISerializationManager serializationManager, ResPath value, IDependencyCollection dependencies,
        bool alwaysWrite = false, ISerializationContext? context = null)
    {
        return new ValueDataNode(value.ToString());
    }

    public ResPath CreateCopy(ISerializationManager serializationManager, ResPath source,
        IDependencyCollection dependencies, SerializationHookContext hookCtx, ISerializationContext? context = null)
    {
        return new ResPath(source.ToString());
    }
}
