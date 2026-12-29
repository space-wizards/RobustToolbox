using System;
using System.Reflection;
using Robust.Shared.IoC;

namespace Robust.Shared.ContentPack
{
    public static class ModLoaderExt
    {
        public static bool IsContentType(this IModLoader modLoader, Type type)
        {
            // It should be noted that this method is circumventable IF content could inherit Type.
            // it cannot, luckily.
            return modLoader.IsContentAssembly(type.Assembly);
        }

        public static bool IsContentTypeAccessAllowed(this IModLoader modLoader, Type type)
        {
            // Delegate constructors take a raw function pointer.
            if (type.IsAssignableTo(typeof(Delegate)))
                return false;

            return modLoader.IsContentType(type) || type.GetCustomAttribute(typeof(ContentAccessAllowedAttribute)) != null;
        }

        /// <summary>
        /// Check whether a type can be constructed by APIs that are shared between the engine and sandboxed content.
        /// </summary>
        /// <remarks>
        /// Always true if content isn't sandboxed, or if there is no mod loader yet, as no content can be running then.
        /// </remarks>
        internal static bool IsSandboxConstructionAllowed(this IDependencyCollection dependencies, Type type)
        {
            return !dependencies.TryResolveType<IModLoaderInternal>(out var modLoader)
                   || !modLoader.SandboxingEnabled
                   || modLoader.IsContentTypeAccessAllowed(type);
        }
    }
}
