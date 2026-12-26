using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Robust.Client.UserInterface;
using SDL3;

namespace Robust.Client.Graphics.Clyde;

internal partial class Clyde
{
    private sealed partial class Sdl3WindowingImpl : IFileDialogManagerImplementation
    {
        public async Task<(string? Path, int FilterIndex)> OpenFile(FileDialogFilters? filters)
        {
            return await ShowFileDialogOfType(SDL.SDL_FILEDIALOG_OPENFILE, filters);
        }

        public async Task<(string? Path, int FilterIndex)> SaveFile(FileDialogFilters? filters)
        {
            return await ShowFileDialogOfType(SDL.SDL_FILEDIALOG_SAVEFILE, filters);
        }

        private unsafe Task<(string? Path, int FilterIndex)> ShowFileDialogOfType(int type, FileDialogFilters? filters)
        {
            var props = SDL.SDL_CreateProperties();

            SDL.SDL_DialogFileFilter* filtersAlloc = null;
            // Content can implement these lists, so only read them once.
            var groups = filters?.Groups.Select(ConvertFilterGroup).ToArray();
            if (groups != null)
            {
                filtersAlloc = (SDL.SDL_DialogFileFilter*)NativeMemory.Alloc(
                    (UIntPtr)groups.Length,
                    (UIntPtr)sizeof(SDL.SDL_DialogFileFilter));

                SDL.SDL_SetNumberProperty(props, SDL.SDL_PROP_FILE_DIALOG_NFILTERS_NUMBER, groups.Length);
                SDL.SDL_SetPointerProperty(props, SDL.SDL_PROP_FILE_DIALOG_FILTERS_POINTER, (nint)filtersAlloc);

                // All these mallocs aren't gonna win any performance awards, but oh well.
                for (var i = 0; i < groups.Length; i++)
                {
                    var (name, pattern) = groups[i];
                    filtersAlloc[i].name = StringToNative(name);
                    filtersAlloc[i].pattern = StringToNative(pattern);
                }
            }

            // NOTE: Giving a parent window is required to avoid the file dialog being blocking on macOS.
            var mainWindow = (Sdl3WindowReg)_clyde._mainWindow!;
            SDL.SDL_SetPointerProperty(props, SDL.SDL_PROP_FILE_DIALOG_WINDOW_POINTER, mainWindow.Sdl3Window);

            var task = ShowFileDialogWithProperties(type, props);

            SDL.SDL_DestroyProperties(props);

            if (filtersAlloc != null)
            {
                for (var i = 0; i < groups!.Length; i++)
                {
                    var filter = filtersAlloc[i];
                    NativeMemory.Free(filter.name);
                    NativeMemory.Free(filter.pattern);
                }

                NativeMemory.Free(filtersAlloc);
            }

            return task;
        }

        private static unsafe byte* StringToNative(string str)
        {
            var byteCount = Encoding.UTF8.GetByteCount(str);

            var mem = (byte*) NativeMemory.Alloc((nuint)(byteCount + 1));
            Encoding.UTF8.GetBytes(str, new Span<byte>(mem, byteCount));
            mem[byteCount] = 0; // null-terminate

            return mem;
        }

        private (string name, string pattern) ConvertFilterGroup(FileDialogFilters.Group group)
        {
            var name = string.Join(", ", group.Extensions.Select(e => $"*.{e}"));
            var pattern = string.Join(";", group.Extensions);
            return (name, pattern);
        }

        private unsafe Task<(string? Path, int FilterIndex)> ShowFileDialogWithProperties(int type, uint properties)
        {
            var tcs = new TaskCompletionSource<(string? Path, int FilterIndex)>();

            var gcHandle = GCHandle.Alloc(new FileDialogState
            {
                Parent = this,
                Tcs = tcs
            });

            SDL.SDL_ShowFileDialogWithProperties(
                type,
                &FileDialogCallback,
                (void*)GCHandle.ToIntPtr(gcHandle),
                properties);

            return tcs.Task;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static unsafe void FileDialogCallback(void* userdata, byte** filelist, int filter)
        {
            var stateHandle = GCHandle.FromIntPtr((IntPtr)userdata);
            var state = (FileDialogState)stateHandle.Target!;
            stateHandle.Free();

            if (filelist == null)
            {
                // Error
                state.Parent._sawmill.Error("File dialog failed: {error}", SDL.SDL_GetError());
                state.Tcs.SetResult((null, -1));
                return;
            }

            // Handles null (cancelled/none selected) transparently.
            var str = Marshal.PtrToStringUTF8((nint) filelist[0]);
            state.Tcs.SetResult((str, filter));
        }

        private sealed class FileDialogState
        {
            public required Sdl3WindowingImpl Parent;
            public required TaskCompletionSource<(string? Path, int FilterIndex)> Tcs;
        }
    }
}
