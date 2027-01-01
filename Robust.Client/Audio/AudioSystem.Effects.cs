using Robust.Client.Audio.Effects;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Effects;
using Robust.Shared.GameObjects;

namespace Robust.Client.Audio;

public sealed partial class AudioSystem
{
    [SubscribeLocalEvent]
    private void OnEffectAdd(Entity<AudioEffectComponent> ent, ref ComponentAdd args)
    {
        ent.Comp.Effect = _audio.CreateAudioEffect();
    }

    [SubscribeLocalEvent]
    private void OnEffectShutdown(Entity<AudioEffectComponent> ent, ref ComponentShutdown args)
    {
        SetSlotEffects(ent, null);

        if (ent.Comp.Effect is AudioEffect effect)
        {
            effect.Dispose();
        }
    }

    [SubscribeLocalEvent]
    private void OnAuxiliaryAdd(Entity<AudioAuxiliaryComponent> ent, ref ComponentAdd args)
    {
        ent.Comp.Auxiliary = _audio.CreateAuxiliaryAudio();
    }

    [SubscribeLocalEvent]
    private void OnAuxiliaryShutdown(Entity<AudioAuxiliaryComponent> ent, ref ComponentShutdown args)
    {
        ent.Comp.Auxiliary.Dispose();
    }

    [SubscribeLocalEvent]
    private void OnEffectAuto(Entity<AudioEffectComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        UpdateEffect(ent);
    }

    /// <inheritdoc />
    protected override void UpdateEffect(Entity<AudioEffectComponent> ent)
    {
        // OpenAL copies the effect into the slot, so changes don't do anything until it gets set again
        SetSlotEffects(ent, ent.Comp.Effect);
    }

    /// <summary>
    /// Sets the effect on every auxiliary slot that is using the specified effect entity.
    /// </summary>
    private void SetSlotEffects(EntityUid uid, IAudioEffect? effect)
    {
        var query = AllEntityQuery<AudioAuxiliaryComponent>();

        while (query.MoveNext(out var auxiliary))
        {
            if (auxiliary.Effect == uid)
                auxiliary.Auxiliary.SetEffect(effect);
        }
    }

    /// <summary>
    /// Sends the audio source to the auxiliary slot set on the component.
    /// </summary>
    private void ApplyAuxiliary(AudioComponent component)
    {
        component.Source.SetAuxiliary(CompOrNull<AudioAuxiliaryComponent>(component.Auxiliary)?.Auxiliary);
    }

    [SubscribeLocalEvent]
    private void OnAuxiliaryAuto(Entity<AudioAuxiliaryComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        if (TryComp<AudioEffectComponent>(ent.Comp.Effect, out var effectComp))
        {
            ent.Comp.Auxiliary.SetEffect(effectComp.Effect);
        }
        else
        {
            ent.Comp.Auxiliary.SetEffect(null);
        }

        // Entity states are applied one at a time, so audio using this may have started before we had a slot to give it
        var query = AllEntityQuery<AudioComponent>();

        while (query.MoveNext(out var audio))
        {
            if (audio.Auxiliary == ent.Owner)
                ApplyAuxiliary(audio);
        }
    }

    public override void SetAuxiliary(EntityUid uid, AudioComponent audio, EntityUid? auxUid)
    {
        base.SetAuxiliary(uid, audio, auxUid);
        ApplyAuxiliary(audio);
    }

    public override void SetEffect(EntityUid auxUid, AudioAuxiliaryComponent aux, EntityUid? effectUid)
    {
        base.SetEffect(auxUid, aux, effectUid);
        if (TryComp<AudioEffectComponent>(aux.Effect, out var effectComp))
        {
            aux.Auxiliary.SetEffect(effectComp.Effect);
        }
        else
        {
            aux.Auxiliary.SetEffect(null);
        }
    }
}
