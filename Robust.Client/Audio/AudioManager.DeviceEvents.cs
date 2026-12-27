using System;
using System.Runtime.InteropServices;
using System.Threading;
using OpenTK.Audio.OpenAL;

namespace Robust.Client.Audio;

internal partial class AudioManager
{
    // Bindings for ALC_SOFT_system_events, which OpenTK doesn't have ;(
    // https://github.com/kcat/openal-soft/blob/1.24.3/include/AL/alext.h

    internal const int AlcPlaybackDeviceSoft = 0x19D4;
    private const int AlcEventTypeDefaultDeviceChangedSoft = 0x19D6;
    internal const int AlcEventTypeDeviceAddedSoft = 0x19D7;
    private const int AlcEventTypeDeviceRemovedSoft = 0x19D8;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void AlcEventProcSoft(
        int eventType,
        int deviceType,
        IntPtr device,
        int length,
        IntPtr message,
        IntPtr userParam);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte AlcEventControlSoftDelegate(int count, int[] events, byte enable);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void AlcEventCallbackSoftDelegate(AlcEventProcSoft? callback, IntPtr userParam);

    private AlcEventCallbackSoftDelegate? _alcEventCallback;

    // OpenAL holds on to this so it has to be kept alive for as long as it's registered.
    private AlcEventProcSoft? _deviceEventProc;

    // Set from OpenAL's threads.
    private int _audioDevicesChanged;

    /// <inheritdoc />
    public event Action? AudioDevicesChanged;

    private void InitializeDeviceEvents()
    {
        if (!ALC.IsExtensionPresent(ALDevice.Null, "ALC_SOFT_system_events"))
        {
            OpenALSawmill.Debug("ALC_SOFT_system_events is unavailable, audio device changes will not be detected.");
            return;
        }

        var control = LoadAlcDelegate<AlcEventControlSoftDelegate>("alcEventControlSOFT");
        var callback = LoadAlcDelegate<AlcEventCallbackSoftDelegate>("alcEventCallbackSOFT");
        if (control == null || callback == null)
            return;

        _alcEventCallback = callback;
        _deviceEventProc = OnDeviceEvent;
        callback(_deviceEventProc, IntPtr.Zero);

        int[] events =
        [
            AlcEventTypeDefaultDeviceChangedSoft,
            AlcEventTypeDeviceAddedSoft,
            AlcEventTypeDeviceRemovedSoft,
        ];

        if (control(events.Length, events, 1) == 0)
            _checkAlcError(ALDevice.Null);
    }

    private void ShutdownDeviceEvents()
    {
        _alcEventCallback?.Invoke(null, IntPtr.Zero);
        _alcEventCallback = null;
        _deviceEventProc = null;
    }

    /// <remarks>
    /// Called from OpenAL's threads.
    /// </remarks>
    internal void OnDeviceEvent(
        int eventType,
        int deviceType,
        IntPtr device,
        int length,
        IntPtr message,
        IntPtr userParam)
    {
        if (deviceType == AlcPlaybackDeviceSoft)
            Interlocked.Exchange(ref _audioDevicesChanged, 1);
    }

    private void UpdateDeviceEvents()
    {
        if (Interlocked.Exchange(ref _audioDevicesChanged, 0) == 0)
            return;

        OpenALSawmill.Debug("Audio output devices changed.");
        AudioDevicesChanged?.Invoke();
    }
}
