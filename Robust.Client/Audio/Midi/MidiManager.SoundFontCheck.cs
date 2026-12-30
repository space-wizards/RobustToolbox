using System;
using System.Buffers.Binary;

namespace Robust.Client.Audio.Midi;

internal sealed partial class MidiManager
{
    // TODO: Properly bump natives when Github is not being stupid
    // This check can be removed once Fluidsynth is at least 2.6.4.

    // Order and record sizes of the sections in the "pdta" list, Fluidsynth does not accept any other order.
    private static readonly (string Id, int Size)[] SoundfontSections =
    {
        ("phdr", 38),
        ("pbag", 4),
        ("pmod", 10),
        ("pgen", 4),
        ("inst", 22),
        ("ibag", 4),
        ("imod", 10),
        ("igen", 4),
        ("shdr", 46),
    };

    // GEN_LAST in Fluidsynth.
    private const int GeneratorCount = 63;

    private const int SampleTypeVorbis = 0x10;
    private const int SampleTypeRom = 0x8000;

    /// <summary>
    ///     Checks for values that make Fluidsynth access memory out of bounds.
    /// </summary>
    /// <remarks>
    ///     This has to read the file the same way as Fluidsynth, which does not pad chunks.
    /// </remarks>
    internal static bool IsSafeSoundfont(ReadOnlySpan<byte> data)
    {
        if (!TryReadChunk(ref data, "RIFF", out var riff)
            || !data.IsEmpty
            || !TryReadId(ref riff, "sfbk")
            || !TryReadList(ref riff, "INFO", out _)
            || !TryReadList(ref riff, "sdta", out var sdta)
            || !TryReadList(ref riff, "pdta", out var pdta))
        {
            return false;
        }

        scoped var samples = ReadOnlySpan<byte>.Empty;
        if (!sdta.IsEmpty && !TryReadChunk(ref sdta, "smpl", out samples))
            return false;

        foreach (var (id, size) in SoundfontSections)
        {
            if (!TryReadChunk(ref pdta, id, out var section) || section.Length % size != 0)
                return false;

            var safe = id switch
            {
                "pmod" or "imod" => AreModulatorsSafe(section, size),
                "shdr" => AreSamplesSafe(section, size, samples.Length / 2),
                _ => true,
            };

            if (!safe)
                return false;
        }

        return true;
    }

    private static bool AreModulatorsSafe(ReadOnlySpan<byte> section, int size)
    {
        for (; !section.IsEmpty; section = section[size..])
        {
            // Fluidsynth truncates the destination to a byte.
            if (section[2] >= GeneratorCount)
                return false;
        }

        return true;
    }

    private static bool AreSamplesSafe(ReadOnlySpan<byte> section, int size, int sampleCount)
    {
        // The last record is a terminator.
        for (; section.Length > size; section = section[size..])
        {
            var type = BinaryPrimitives.ReadUInt16LittleEndian(section[44..]);
            if ((type & SampleTypeRom) != 0)
                continue;

            if ((type & SampleTypeVorbis) != 0 || BinaryPrimitives.ReadUInt32LittleEndian(section[24..]) > sampleCount)
                return false;
        }

        return true;
    }

    private static bool TryReadList(ref ReadOnlySpan<byte> data, string id, out ReadOnlySpan<byte> list)
    {
        return TryReadChunk(ref data, "LIST", out list) && TryReadId(ref list, id);
    }

    private static bool TryReadChunk(ref ReadOnlySpan<byte> data, string id, out ReadOnlySpan<byte> chunk)
    {
        chunk = default;

        if (!TryReadId(ref data, id) || data.Length < 4)
            return false;

        var size = BinaryPrimitives.ReadUInt32LittleEndian(data);
        data = data[4..];

        if (size > data.Length)
            return false;

        chunk = data[..(int) size];
        data = data[(int) size..];
        return true;
    }

    private static bool TryReadId(ref ReadOnlySpan<byte> data, string id)
    {
        if (data.Length < 4)
            return false;

        for (var i = 0; i < 4; i++)
        {
            if (data[i] != id[i])
                return false;
        }

        data = data[4..];
        return true;
    }
}
