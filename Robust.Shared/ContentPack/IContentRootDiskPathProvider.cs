using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Robust.Shared.Utility;

namespace Robust.Shared.ContentPack
{
    /// <summary>
    /// Implemented by an <see cref="IContentRoot"/> whose files live on disk
    /// </summary>
    /// <remarks>
    /// That's used for assembly loading from disk, hot reload, and some debug commands
    /// </remarks>
    public interface IContentRootDiskPathProvider
    {
        /// <summary>
        /// Gets the absolute disk path of the file at <paramref name="relPath"/>, if it exists on disk
        /// </summary>
        /// <param name="relPath">Path relative to this root, as for <see cref="IContentRoot.TryGetFile"/></param>
        /// <param name="diskPath">Absolute path of the file on disk</param>
        /// <returns>True if the file exists and is a plain file on disk</returns>
        bool TryGetDiskFilePath(ResPath relPath, [NotNullWhen(true)] out string? diskPath);

        /// <summary>
        /// Disk directories that hold this root's files.
        /// All served files that are stored on disk should be inside these directories.
        /// </summary>
        IEnumerable<string> GetDiskDirectories();
    }
}
