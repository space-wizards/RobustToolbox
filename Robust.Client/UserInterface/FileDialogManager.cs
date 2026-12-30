using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Robust.Client.Graphics;
using Robust.Shared.Console;
using Robust.Shared.IoC;

namespace Robust.Client.UserInterface;

internal sealed class FileDialogManager(IClydeInternal clyde) : IFileDialogManager
{
    private static FileShare Validate(FileAccess access, FileShare? share)
    {
        if ((access & FileAccess.ReadWrite) != access)
            throw new ArgumentException("Invalid file access specified");

        var realShare = share ?? (access == FileAccess.Read ? FileShare.Read : FileShare.None);

        if ((realShare & (FileShare.ReadWrite | FileShare.Delete)) != realShare)
            throw new ArgumentException("Invalid file share specified");

        return realShare;
    }

    private async Task<(string? Path, int FilterIndex)> Prompt(bool isSave, FileDialogFilters? filters)
    {
        if (clyde.FileDialogImpl is { } impl)
            return isSave ? await impl.SaveFile(filters) : await impl.OpenFile(filters);

        return (null, -1);
    }

    public async Task<(Stream?, string?)> GetFileAndName(
        FileDialogFilters? filters = null,
        FileAccess access = FileAccess.ReadWrite,
        FileShare? share = null)
    {
        var (name, _) = await Prompt(false, filters);

        if (name == null) return (null, null);

        var path = Path.GetFileName(name);
        return (File.Open(name, FileMode.Open, access, Validate(access, share)), path);
    }

    public async Task<string?> GetName(
        FileDialogFilters? filters = null,
        FileAccess access = FileAccess.ReadWrite,
        FileShare? share = null)
    {
        Validate(access, share);
        var (name, _) = await Prompt(false, filters);

        return name == null ? null : Path.GetFileName(name);
    }

    public async Task<Stream?> OpenFile(
        FileDialogFilters? filters = null,
        FileAccess access = FileAccess.ReadWrite,
        FileShare? share = null)
    {
        var realShare = Validate(access, share);
        var (name, _) = await Prompt(false, filters);

        return name == null ? null : File.Open(name, FileMode.Open, access, realShare);
    }

    public async Task<(Stream, bool)?> SaveFile(
        FileDialogFilters? filters,
        bool truncate = true,
        FileAccess access = FileAccess.ReadWrite,
        FileShare share = FileShare.None,
        bool appendExtension = false)
    {
        Validate(access, share);

        // Content could change the filters while the dialog is open.
        filters = CopyFilters(filters);
        var (name, filter) = await Prompt(true, filters);

        if (name == null) return null;

        if (appendExtension)
            name = AppendExtension(name, filters, filter);

        try
        {
            return (File.Open(name, truncate ? FileMode.Truncate : FileMode.Open, access, share), true);
        }
        catch (FileNotFoundException)
        {
            return (File.Open(name, FileMode.Create, access, share), false);
        }
    }

    private static FileDialogFilters? CopyFilters(FileDialogFilters? filters)
    {
        if (filters == null)
            return null;

        return new FileDialogFilters(filters.Groups
            .Select(g => new FileDialogFilters.Group(g.Extensions.ToArray()))
            .ToArray());
    }

    private static bool IsValidExtension(string extension)
    {
        return extension.Length != 0
               && extension.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.');
    }

    private static string AppendExtension(string name, FileDialogFilters? filters, int filterIndex)
    {
        if (filters == null || filterIndex < 0 || filterIndex >= filters.Groups.Count)
            return name;

        var group = filters.Groups[filterIndex];

        if (group.Extensions.Count == 0 || group.Extensions.Contains("*"))
            return name;

        foreach (var filterGroup in filters.Groups)
        {
            foreach (var ext in filterGroup.Extensions)
            {
                if (name.EndsWith("." + ext, StringComparison.OrdinalIgnoreCase))
                    return name;
            }
        }

        if (File.Exists(name))
            return name;

        // Don't let the extension change which folder gets written to.
        if (!IsValidExtension(group.Extensions[0]))
            return name;

        var appended = $"{name}.{group.Extensions[0]}";
        return File.Exists(appended) ? name : appended;
    }
}

public sealed class OpenFileCommand : LocalizedCommands
{
    public override string Command => "testopenfile";

    public override async void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var stream = await IoCManager.Resolve<IFileDialogManager>().OpenFile();
        stream?.Dispose();
    }
}
