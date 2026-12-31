using OpenTK.Audio.OpenAL;
using Robust.Shared.Audio.Effects;

namespace Robust.Client.Audio.Effects;

/// <inheritdoc />
internal sealed class AuxiliaryAudio : IAuxiliaryAudio
{
    /// <summary>
    /// Handle to the AL effect slot, or 0 if this was disposed.
    /// </summary>
    internal int Handle { get; private set; }

    private readonly AudioManager _master;

    internal AuxiliaryAudio(AudioManager master, int handle)
    {
        _master = master;
        Handle = handle;
    }

    public void Dispose()
    {
        if (Handle == 0)
            return;

        _master.RemoveAuxiliaryAudio(this);
        Handle = 0;
    }

    /// <inheritdoc />
    public void SetEffect(IAudioEffect? effect)
    {
        if (Handle == 0)
            return;

        if (effect is AudioEffect audEffect)
        {
            ALC.EFX.AuxiliaryEffectSlot(Handle, EffectSlotInteger.Effect, audEffect.Handle);
        }
        else
        {
            ALC.EFX.AuxiliaryEffectSlot(Handle, EffectSlotInteger.Effect, 0);
        }

        _master._checkAlError();
    }
}
