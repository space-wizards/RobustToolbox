using System;
using System.Runtime.InteropServices;
using Robust.Shared.Utility;
using Robust.Shared.ViewVariables;

namespace Robust.Client.Audio.Midi;

public struct MidiRendererState
{
    internal FixedArray16<FixedArray128<byte>> NoteVelocities;
    internal FixedArray16<FixedArray128<byte>> Controllers;
    internal FixedArray16<byte> Program;
    internal FixedArray16<byte> ChannelPressure;
    internal FixedArray16<ushort> PitchBend;

    [ViewVariables] internal Span<byte> AsSpan => MemoryMarshal.CreateSpan(ref NoteVelocities[0][0], 4160);

    static unsafe MidiRendererState()
    {
        var s = new MidiRendererState();
        DebugTools.Assert(s.AsSpan.Length == sizeof(MidiRendererState),
            $"{nameof(MidiRendererState)}'s {nameof(AsSpan)} length does not match struct size! Was: {s.AsSpan.Length} Expected: {sizeof(MidiRendererState)}");
    }

    public MidiRendererState()
    {
        NoteVelocities = default;
        Program = default;
        ChannelPressure = default;
        PitchBend = default;
        Controllers = default;

        // PitchBend is at 8192 by default.
        PitchBend.AsSpan.Fill(8192);

        // Controller defaults
        var controllerDefaults = new FixedArray128<byte>();

        // Bank selection default
        controllerDefaults[0] = 0;

        // Volume controller default
        controllerDefaults[7] = 100;

        // Balance controller default
        controllerDefaults[8] = 64;

        // Pan controller default
        controllerDefaults[10] = 64;

        // Expression controller default
        controllerDefaults[11] = 127;

        // Controller 11 default
        controllerDefaults[43] = 127;

        // Sound controllers 1 to 10 defaults
        controllerDefaults[70] = 64;
        controllerDefaults[71] = 64;
        controllerDefaults[72] = 64;
        controllerDefaults[73] = 64;
        controllerDefaults[74] = 64;
        controllerDefaults[75] = 64;
        controllerDefaults[76] = 64;
        controllerDefaults[77] = 64;
        controllerDefaults[78] = 64;
        controllerDefaults[79] = 64;

        // Portamento default
        controllerDefaults[84] = 255;

        // Non-Registered Parameter Number defaults
        controllerDefaults[98] = 127; // LSB
        controllerDefaults[99] = 127; // MSB

        // Registered Parameter Number defaults
        controllerDefaults[100] = 127; // LSB
        controllerDefaults[101] = 127; // MSB

        Controllers.AsSpan.Fill(controllerDefaults);
    }
}
