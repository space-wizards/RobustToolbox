using System;
using System.Collections.Generic;

namespace Robust.Client.UserInterface
{
    public sealed class FileDialogFilters
    {
        public FileDialogFilters(IReadOnlyList<Group> groups)
        {
            Groups = groups;
        }

        public FileDialogFilters(params Group[] groups) : this((IReadOnlyList<Group>) groups)
        {
        }

        public IReadOnlyList<Group> Groups { get; }

        internal static bool IsValidExtension(string ext)
        {
            if (ext.Length == 0 || ext.Length > 32)
                return false;

            for (var i = 0; i < ext.Length; i++)
            {
                var c = ext[i];
                var ok = (c >= 'a' && c <= 'z') ||
                         (c >= 'A' && c <= 'Z') ||
                         (c >= '0' && c <= '9') ||
                         c == '_' ||
                         c == '-';
                if (!ok)
                    return false;
            }

            return true;
        }

        public sealed class Group
        {
            public Group(IReadOnlyList<string> extensions)
            {
                for (var i = 0; i < extensions.Count; i++)
                {
                    var ext = extensions[i];
                    if (ext == null)
                        throw new ArgumentNullException(nameof(extensions));

                    if (ext != string.Empty && ext != "*" && !IsValidExtension(ext))
                        throw new ArgumentException($"Invalid file dialog extension: {ext}", nameof(extensions));
                }

                Extensions = extensions;
            }

            public Group(params string[] extensions) : this((IReadOnlyList<string>) extensions)
            {
            }

            public IReadOnlyList<string> Extensions { get; }
        }
    }
}
