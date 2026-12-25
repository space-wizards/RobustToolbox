using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Robust.Shared.Utility;

namespace Robust.Shared.ContentPack
{
    /// <inheritdoc />
    internal sealed class WritableDirProvider : IWritableDirProvider
    {
        // Files that are safe to open from the OS file browser, as we allow content to open one.
        // Do not add anything here that can run code, on any OS.
        private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            "", ".bak", ".bin", ".bmp", ".csv", ".dat", ".dls", ".flac", ".ftl", ".gif", ".jpeg", ".jpg", ".json",
            ".log", ".md", ".mid", ".midi", ".mp3", ".ogg", ".old", ".png", ".rsi", ".sav", ".sf2", ".sf3", ".swsl",
            ".tga", ".tmp", ".toml", ".txt", ".wav", ".webp", ".yaml", ".yml", ".zip", ".zst", ".zstd",
            ".asc", ".sig", ".gpg", ".pgp", ".age"
        };

        // Matches 8.3 names, which are aliases for other files on Windows.
        private static readonly Regex ShortNameRegex = new("~[0-9]");

        private readonly bool _hideRootDir;
        private readonly string[] _protectedPaths;

        public string RootDir { get; }

        string? IWritableDirProvider.RootDir => _hideRootDir ? null : RootDir;

        /// <summary>
        /// Constructs an instance of <see cref="WritableDirProvider"/>.
        /// </summary>
        /// <param name="rootDir">Root file system directory to allow writing.</param>
        /// <param name="hideRootDir">
        /// If true, <see cref="IWritableDirProvider.RootDir"/> is reported as null,
        /// and only files that are safe to open from the OS can be written.
        /// </param>
        /// <param name="protectedPaths">Paths that cannot be written to.</param>
        public WritableDirProvider(DirectoryInfo rootDir, bool hideRootDir, params ResPath[] protectedPaths)
        {
            // FullName does not have a trailing separator, and we MUST have a separator.
            RootDir = rootDir.FullName + Path.DirectorySeparatorChar.ToString();
            _hideRootDir = hideRootDir;
            _protectedPaths = protectedPaths.Select(p => NormalizePath(GetFullPath(p))).ToArray();
        }

        private WritableDirProvider(DirectoryInfo rootDir, bool hideRootDir, string[] protectedPaths)
            : this(rootDir, hideRootDir)
        {
            _protectedPaths = protectedPaths;
        }

        #region File Access

        /// <inheritdoc />
        public void CreateDir(ResPath path)
        {
            var fullPath = GetWritePath(path, allowProtectedRoot: true);
            HidePathErrors(path.ToString(), () => Directory.CreateDirectory(fullPath));
        }

        /// <inheritdoc />
        public void Delete(ResPath path)
        {
            var fullPath = GetFullPath(path);
            CheckRemovable(path, fullPath);

            HidePathErrors(path.ToString(),
                () =>
                {
                    if (Directory.Exists(fullPath))
                    {
                        Directory.Delete(fullPath, true);
                    }
                    else if (File.Exists(fullPath))
                    {
                        File.Delete(fullPath);
                    }

                    return true;
                });
        }

        /// <inheritdoc />
        public bool Exists(ResPath path)
        {
            var fullPath = GetFullPath(path);
            return Directory.Exists(fullPath) || File.Exists(fullPath);
        }

        /// <inheritdoc />
        public (IEnumerable<ResPath> files, IEnumerable<ResPath> directories) Find(string pattern, bool recursive = true)
        {
            if (pattern.Contains(".."))
                throw new InvalidOperationException($"Pattern may not contain '..'. Pattern: {pattern}.");

            var rootLen = RootDir.Length - 1;
            var option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;

            var files = HidePathErrors(pattern, () => Directory.GetFiles(RootDir, pattern, option));
            var dirs = HidePathErrors(pattern, () => Directory.GetDirectories(RootDir, pattern, option));

            var resFiles = new List<ResPath>(files.Length);
            var resDirs = new List<ResPath>(dirs.Length);

            foreach (var file in files)
            {
                if (file.Contains("\\..") || file.Contains("/.."))
                    continue;

                resFiles.Add(ResPath.FromRelativeSystemPath(file.Substring(rootLen)).ToRootedPath());
            }

            foreach (var dir in dirs)
            {
                if (dir.Contains("\\..") || dir.Contains("/.."))
                    continue;

                resDirs.Add(ResPath.FromRelativeSystemPath(dir.Substring(rootLen)).ToRootedPath());
            }

            return (resFiles, resDirs);
        }

        public IEnumerable<string> DirectoryEntries(ResPath path)
        {
            var fullPath = GetFullPath(path);

            if (!Directory.Exists(fullPath))
                yield break;

            foreach (var entry in HidePathErrors(path.ToString(), () => Directory.GetFileSystemEntries(fullPath)))
            {
                yield return Path.GetRelativePath(fullPath, entry);
            }
        }

        /// <inheritdoc />
        public bool IsDir(ResPath path)
        {
            return Directory.Exists(GetFullPath(path));
        }

        /// <inheritdoc />
        public Stream Open(ResPath path, FileMode fileMode, FileAccess access, FileShare share)
        {
            var write = fileMode != FileMode.Open || (access & FileAccess.Write) != 0;
            var fullPath = write ? GetWritePath(path) : GetFullPath(path);
            return HidePathErrors(path.ToString(), () => File.Open(fullPath, fileMode, access, share));
        }

        public IWritableDirProvider OpenSubdirectory(ResPath path)
        {
            if (!IsDir(path))
                throw new FileNotFoundException();

            var dirInfo = new DirectoryInfo(GetFullPath(path));
            return new WritableDirProvider(dirInfo, _hideRootDir, _protectedPaths);
        }

        /// <inheritdoc />
        public void Rename(ResPath oldPath, ResPath newPath)
        {
            CheckRemovable(oldPath, GetFullPath(oldPath));
            RenameProtected(oldPath, newPath);
        }

        /// <summary>
        /// Rename a file even if it is protected, for engine code.
        /// </summary>
        internal void RenameProtected(ResPath oldPath, ResPath newPath)
        {
            var fullOldPath = GetFullPath(oldPath);
            var fullNewPath = GetWritePath(newPath);
            HidePathErrors(oldPath.ToString(),
                () =>
                {
                    File.Move(fullOldPath, fullNewPath);
                    return true;
                });
        }

        public void OpenOsWindow(ResPath path)
        {
            if (!IsDir(path))
                path = path.Directory;

            var fullPath = GetFullPath(path);
            CheckSafeName(path, fullPath);

            if (OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = $"{Environment.GetEnvironmentVariable("SystemRoot")}\\explorer.exe",
                    Arguments = ".",
                    WorkingDirectory = fullPath,
                });
            }
            else if (OperatingSystem.IsMacOS())
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "open",
                    Arguments = ".",
                    WorkingDirectory = fullPath,
                });
            }
            else if (OperatingSystem.IsLinux() || OperatingSystem.IsFreeBSD())
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "xdg-open",
                    Arguments = ".",
                    WorkingDirectory = fullPath,
                });
            }
            else
            {
                throw new NotSupportedException("Opening OS windows not supported on this OS");
            }
        }

        #endregion

        public string GetFullPath(ResPath path)
        {
            if (!path.IsRooted)
            {
                throw new ArgumentException($"Path must be rooted. Path: {path}");
            }

            path = path.Clean();

            return PathHelpers.SafeGetResourcePath(RootDir, path);
        }

        private string GetWritePath(ResPath path, bool allowProtectedRoot = false)
        {
            var fullPath = GetFullPath(path);
            CheckSafeName(path, fullPath);
            CheckNotProtected(path, fullPath, allowProtectedRoot);
            return fullPath;
        }

        private void CheckSafeName(ResPath path, string fullPath)
        {
            if (!_hideRootDir || fullPath.Length <= RootDir.Length)
                return;

            // Directories are also checked, as some are executable (e.g. .app on macOS).
            foreach (var segment in fullPath[RootDir.Length..].Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            {
                var extension = Path.GetExtension(segment);
                if (IsAlias(segment)
                    || !AllowedExtensions.Contains(extension) && !extension[1..].All(char.IsAsciiDigit))
                {
                    throw new ArgumentException($"File name is not allowed: {path}");
                }
            }
        }

        private static bool IsAlias(string segment)
        {
            // Windows can resolve these to a file with another name.
            return segment.Contains(':')
                   || segment.EndsWith('.')
                   || segment.EndsWith(' ')
                   || ShortNameRegex.IsMatch(segment);
        }

        private void CheckRemovable(ResPath path, string fullPath)
        {
            if (_protectedPaths.Length == 0)
                return;

            CheckNotProtected(path, fullPath);

            // Removing a directory also removes everything in it.
            var directory = NormalizePath(fullPath) + Path.DirectorySeparatorChar;
            if (_protectedPaths.Any(p => p.StartsWith(directory, StringComparison.Ordinal)))
                throw new ArgumentException($"Path contains protected files: {path}");

            if (fullPath.Length > RootDir.Length
                && fullPath[RootDir.Length..].Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(IsAlias))
            {
                throw new ArgumentException($"File name is not allowed: {path}");
            }
        }

        private void CheckNotProtected(ResPath path, string fullPath, bool allowRoot = false)
        {
            var normalized = NormalizePath(fullPath);
            foreach (var protectedPath in _protectedPaths)
            {
                if (normalized == protectedPath && !allowRoot
                    || normalized.StartsWith(protectedPath + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                {
                    throw new ArgumentException($"Path is protected: {path}");
                }
            }
        }

        private static string NormalizePath(string path)
        {
            // File systems can be case and normalization insensitive.
            return path.TrimEnd(Path.DirectorySeparatorChar).Normalize(NormalizationForm.FormKC).ToUpperInvariant();
        }

        /// <summary>
        /// IO exceptions contain the real path on disk, don't leak that if we're hiding it.
        /// </summary>
        private T HidePathErrors<T>(string path, Func<T> func)
        {
            if (!_hideRootDir)
                return func();

            try
            {
                return func();
            }
            catch (FileNotFoundException)
            {
                throw new FileNotFoundException($"File not found: {path}", path);
            }
            catch (DirectoryNotFoundException)
            {
                throw new DirectoryNotFoundException($"Directory not found: {path}");
            }
            catch (UnauthorizedAccessException)
            {
                throw new UnauthorizedAccessException($"Access denied: {path}");
            }
            catch (IOException e)
            {
                throw new IOException($"IO error accessing {path}", e.HResult);
            }
        }
    }
}
