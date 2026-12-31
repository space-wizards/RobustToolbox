using System;
using System.Numerics;
using OpenTK.Audio.OpenAL;
using Robust.Client.Audio.Effects;
using Robust.Shared.Audio.Effects;
using Robust.Shared.Audio.Sources;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Maths;

namespace Robust.Client.Audio.Sources;

public abstract class BaseAudioSource : IAudioSource
{
    /*
     * This may look weird having all these methods here however
     * we need to handle disposing plus checking for errors hence we get this.
     */

    /// <summary>
    /// Handle to the AL source.
    /// </summary>
    protected int SourceHandle;

    /// <summary>
    /// Source to the EFX filter if applicable.
    /// </summary>
    protected int FilterHandle;

    /// <summary>
    /// Auxiliary effect slot this source is sending to, or 0 if there is none.
    /// </summary>
    internal int AuxiliaryHandle;

    internal readonly AudioManager Master;

    /// <summary>
    /// Gain set via <see cref="Gain"/> / <see cref="Volume"/>, before any other gains are applied.
    /// </summary>
    private float _gain = 1f;

    /// <summary>
    /// Gain set via <see cref="ClientGain"/>.
    /// </summary>
    private float _clientGain = 1f;

    private float _occlusion;

    /// <summary>
    /// Gain from <see cref="Occlusion"/>. Always 1 if EFX is supported as the lowpass filter applies it instead.
    /// </summary>
    private float _occlusionGain = 1f;

    private bool IsEfxSupported => Master.IsEfxSupported;

    internal BaseAudioSource(AudioManager master, int sourceHandle)
    {
        Master = master;
        SourceHandle = sourceHandle;
    }

    /// <inheritdoc />
    public void Pause()
    {
        AL.SourcePause(SourceHandle);
    }

    /// <inheritdoc />
    public void StartPlaying()
    {
        if (Playing)
            return;

        Playing = true;
    }

    /// <inheritdoc />
    public void StopPlaying()
    {
        if (!Playing)
            return;

        Playing = false;
    }

    /// <inheritdoc />
    public void Restart()
    {
        AL.SourceRewind(SourceHandle);
        StartPlaying();
    }

    /// <inheritdoc />
    public virtual bool Playing
    {
        get
        {
            _checkDisposed();
            var state = AL.GetSource(SourceHandle, ALGetSourcei.SourceState);
            Master._checkAlError();
            return state == (int)ALSourceState.Playing;
        }
        set
        {
            _checkDisposed();

            if (value)
            {
                AL.SourcePlay(SourceHandle);
            }
            else
            {
                AL.SourceStop(SourceHandle);
            }


            Master._checkAlError();
        }
    }

    /// <inheritdoc />
    public bool Looping
    {
        get
        {
            _checkDisposed();
            AL.GetSource(SourceHandle, ALSourceb.Looping, out var ret);
            Master._checkAlError();
            return ret;
        }
        set
        {
            _checkDisposed();
            AL.Source(SourceHandle, ALSourceb.Looping, value);
            Master._checkAlError();
        }
    }

    /// <inheritdoc />
    public bool Global
    {
        get
        {
            _checkDisposed();
            AL.GetSource(SourceHandle, ALSourceb.SourceRelative, out var value);
            Master._checkAlError();
            return value;
        }
        set
        {
            _checkDisposed();
            AL.Source(SourceHandle, ALSourceb.SourceRelative, value);
            Master._checkAlError();
        }
    }

    /// <inheritdoc />
    public virtual Vector2 Position
    {
        get
        {
            _checkDisposed();
            AL.GetSource(SourceHandle, ALSource3f.Position, out var x, out var y, out _);
            Master._checkAlError();
            return new Vector2(x, y);
        }
        set
        {
            _checkDisposed();

            var (x, y) = value;

            if (!AreFinite(x, y))
            {
                return;
            }

            AL.Source(SourceHandle, ALSource3f.Position, x, y, 0);
            Master._checkAlError();
        }
    }

    /// <inheritdoc />
    public float Pitch
    {
        get
        {
            _checkDisposed();
            AL.GetSource(SourceHandle, ALSourcef.Pitch, out var value);
            Master._checkAlError();
            return value;
        }
        set
        {
            _checkDisposed();
            AL.Source(SourceHandle, ALSourcef.Pitch, value);
            Master._checkAlError();
        }
    }

    /// <inheritdoc />
    public float Volume
    {
        get
        {
            var gain = Gain;
            var volume = SharedAudioSystem.GainToVolume(gain);
            return volume;
        }
        set => Gain = SharedAudioSystem.VolumeToGain(value);
    }

    /// <inheritdoc />
    public float Gain
    {
        get => _gain;
        set
        {
            if (float.IsNaN(value))
            {
                Master.LogError($"Tried to set NaN gain, setting audio source to 0f: {Environment.StackTrace}");
                value = 0f;
            }

            _gain = value;
            RefreshGain();
        }
    }

    /// <inheritdoc />
    public float FinalGain => _gain * _clientGain * _occlusionGain;

    /// <inheritdoc />
    public float ClientGain
    {
        get => _clientGain;
        set
        {
            if (float.IsNaN(value))
            {
                Master.LogError($"Tried to set NaN client gain, setting audio source to 0f: {Environment.StackTrace}");
                value = 0f;
            }

            _clientGain = value;
            RefreshGain();
        }
    }

    /// <inheritdoc />
    public float MaxDistance
    {
        get
        {
            _checkDisposed();
            AL.GetSource(SourceHandle, ALSourcef.MaxDistance, out var value);
            Master._checkAlError();
            return value;
        }
        set
        {
            _checkDisposed();
            AL.Source(SourceHandle, ALSourcef.MaxDistance, value);
            Master.LogALError($"MaxDistance is {value:0.00}");
        }
    }

    /// <inheritdoc />
    public float RolloffFactor
    {
        get
        {
            _checkDisposed();
            AL.GetSource(SourceHandle, ALSourcef.RolloffFactor, out var value);
            Master._checkAlError();
            return value;
        }
        set
        {
            _checkDisposed();
            AL.Source(SourceHandle, ALSourcef.RolloffFactor, value);
            Master.LogALError($"RolloffFactor is {value:0.00}");
        }
    }

    /// <inheritdoc />
    public float ReferenceDistance
    {
        get
        {
            _checkDisposed();
            AL.GetSource(SourceHandle, ALSourcef.ReferenceDistance, out var value);
            Master._checkAlError();
            return value;
        }
        set
        {
            _checkDisposed();
            AL.Source(SourceHandle, ALSourcef.ReferenceDistance, value);
            Master.LogALError($"ReferenceDistance is {value:0.00}");
        }
    }

    /// <inheritdoc />
    public float Occlusion
    {
        get => _occlusion;
        set
        {
            _checkDisposed();
            var cutoff = MathF.Exp(-value * 1);
            var gain = MathF.Pow(cutoff, 0.1f);
            if (IsEfxSupported)
            {
                SetOcclusionEfx(gain, cutoff);
            }
            else
            {
                _occlusionGain = gain * gain * gain;
                RefreshGain();
            }

            _occlusion = value;
            Master._checkAlError();
        }
    }

    /// <inheritdoc />
    public float PlaybackPosition
    {
        get
        {
            _checkDisposed();
            AL.GetSource(SourceHandle, ALSourcef.SecOffset, out var value);
            Master._checkAlError();
            return value;
        }
        set
        {
            _checkDisposed();

            value = MathF.Max(value, 0f);
            AL.Source(SourceHandle, ALSourcef.SecOffset, value);
            Master._checkAlError($"Tried to set invalid playback position of {value:0.00}");
        }
    }

    /// <inheritdoc />
    public Vector2 Velocity
    {
        get
        {
            _checkDisposed();

            AL.GetSource(SourceHandle, ALSource3f.Velocity, out var x, out var y, out _);
            Master._checkAlError();
            return new Vector2(x, y);
        }
        set
        {
            _checkDisposed();

            var (x, y) = value;

            if (!AreFinite(x, y))
            {
                return;
            }

            AL.Source(SourceHandle, ALSource3f.Velocity, x, y, 0);
            Master._checkAlError();
        }
    }

    void IAudioSource.SetAuxiliary(IAuxiliaryAudio? audio)
    {
        _checkDisposed();
        if (!IsEfxSupported)
            return;

        AuxiliaryHandle = audio is AuxiliaryAudio impAudio ? impAudio.Handle : 0;
        ALC.EFX.Source(SourceHandle, EFXSourceInteger3.AuxiliarySendFilter, AuxiliaryHandle, 0, 0);
        Master._checkAlError();
    }

    private void SetOcclusionEfx(float gain, float cutoff)
    {
        if (FilterHandle == 0)
        {
            FilterHandle = ALC.EFX.GenFilter();
            ALC.EFX.Filter(FilterHandle, FilterInteger.FilterType, (int) FilterType.Lowpass);
        }

        ALC.EFX.Filter(FilterHandle, FilterFloat.LowpassGain, gain);
        ALC.EFX.Filter(FilterHandle, FilterFloat.LowpassGainHF, cutoff);
        AL.Source(SourceHandle, ALSourcei.EfxDirectFilter, FilterHandle);
    }

    protected static bool AreFinite(float x, float y)
    {
        if (float.IsFinite(x) && float.IsFinite(y))
        {
            return true;
        }

        return false;
    }

    ~BaseAudioSource()
    {
        Dispose(false);
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected abstract void Dispose(bool disposing);

    protected bool _isDisposed()
    {
        return SourceHandle == -1;
    }

    protected void _checkDisposed()
    {
        if (SourceHandle == -1)
        {
            throw new ObjectDisposedException(nameof(BaseAudioSource));
        }
    }

    /// <summary>
    /// Sends <see cref="FinalGain"/> to OpenAL. Call this whenever one of the gains it's made of changes.
    /// </summary>
    private void RefreshGain()
    {
        _checkDisposed();
        AL.Source(SourceHandle, ALSourcef.Gain, FinalGain);
        Master.LogALError($"Gain is {_gain:0.00}, client gain is {_clientGain:0.00} and occlusion gain is {_occlusionGain:0.00}. EFX supported: {IsEfxSupported}");
    }
}
