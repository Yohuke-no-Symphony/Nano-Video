using System.Buffers.Binary;
using NanoVideo.Localization;

namespace NanoVideo.Media;

internal ref struct MidiReader(ReadOnlySpan<byte> data)
{
    private ReadOnlySpan<byte> remaining = data;

    internal readonly bool HasData => !remaining.IsEmpty;

    internal ReadOnlySpan<byte> Read(int count)
    {
        if ((uint)count > (uint)remaining.Length)
        {
            throw new InvalidDataException(LanguageCatalog.Get("MidiIncompleteChunk"));
        }
        var result = remaining[..count];
        remaining = remaining[count..];
        return result;
    }

    internal byte ReadByte() => Read(1)[0];

    internal byte ReadDataByte()
    {
        var value = ReadByte();
        return value < 128 ? value : throw new InvalidDataException(LanguageCatalog.Get("MidiInvalidByte"));
    }

    internal ushort ReadUInt16() => BinaryPrimitives.ReadUInt16BigEndian(Read(2));

    internal MidiReader ReadChunk(ReadOnlySpan<byte> name)
    {
        if (!Read(4).SequenceEqual(name))
        {
            throw new InvalidDataException(LanguageCatalog.Get("MidiMissingChunk"));
        }
        return new(Read(BinaryPrimitives.ReadInt32BigEndian(Read(4))));
    }

    internal int ReadVariableLength()
    {
        var value = 0;
        for (var i = 0; i < 4; i++)
        {
            var next = ReadByte();
            value = (value << 7) | (next & 0x7f);
            if ((next & 0x80) == 0)
            {
                return value;
            }
        }
        throw new InvalidDataException(LanguageCatalog.Get("MidiVariableLengthOverflow"));
    }
}
