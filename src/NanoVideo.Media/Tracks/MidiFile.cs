using System.Text;
using NanoVideo.Localization;

namespace NanoVideo.Media;

internal sealed class MidiFile
{
    internal List<MidiTrack> Tracks { get; } = [];
    internal List<(long Start, long End, int Track, int Pitch, int Velocity, int Channel)> Notes { get; } = [];
    internal SortedDictionary<long, int> Tempos { get; } = new() { [0] = 500000 };
    internal SortedDictionary<long, (int Numerator, int Denominator)> Meters { get; } = new() { [0] = (4, 4) };
    internal List<(long Tick, string Text, int Track)> Markers { get; } = [];
    internal int Division { get; }
    internal long EndTick { get; private set; }

    internal MidiFile(ReadOnlySpan<byte> data, CancellationToken token)
    {
        var input = new MidiReader(data);
        var header = input.ReadChunk("MThd"u8);
        var format = header.ReadUInt16();
        var count = header.ReadUInt16();
        Division = header.ReadUInt16();
        if (format > 1 || (Division & 0x8000) != 0)
        {
            throw new NotSupportedException(LanguageCatalog.Get("MidiUnsupportedFormat"));
        }
        if (Division == 0 || count == 0 || format == 0 && count != 1)
        {
            throw new InvalidDataException(LanguageCatalog.Get("MidiInvalidHeader"));
        }
        for (var track = 0; track < count; track++)
        {
            ReadTrack(input.ReadChunk("MTrk"u8), track, token);
        }
    }

    private void ReadTrack(MidiReader input, int index, CancellationToken token)
    {
        var active = new Dictionary<(int Channel, int Pitch), Queue<(long Tick, int Velocity)>>();
        var name = LanguageCatalog.Format("MidiDefaultTrackName", index + 1);
        var tick = 0L;
        byte running = 0;
        while (input.HasData)
        {
            token.ThrowIfCancellationRequested();
            tick += input.ReadVariableLength();
            var first = input.ReadByte();
            if (first == 0xff)
            {
                running = 0;
                var type = input.ReadByte();
                var payload = input.Read(input.ReadVariableLength());
                if (type == 0x2f)
                {
                    break;
                }
                switch (type)
                {
                    case 3:
                        name = Encoding.UTF8.GetString(payload);
                        break;
                    case 6 or 7:
                        Markers.Add((tick, Encoding.UTF8.GetString(payload), index));
                        break;
                    case 0x51:
                        if (payload.Length != 3 || (payload[0] | payload[1] | payload[2]) == 0)
                        {
                            throw new InvalidDataException(LanguageCatalog.Get("MidiInvalidTempo"));
                        }
                        Tempos[tick] = (payload[0] << 16) | (payload[1] << 8) | payload[2];
                        break;
                    case 0x58:
                        if (payload.Length != 4 || payload[0] == 0 || payload[1] >= 31)
                        {
                            throw new InvalidDataException(LanguageCatalog.Get("MidiInvalidTimeSignature"));
                        }
                        Meters[tick] = (payload[0], 1 << payload[1]);
                        break;
                }
                continue;
            }
            if (first is 0xf0 or 0xf7)
            {
                running = 0;
                input.Read(input.ReadVariableLength());
                continue;
            }
            if (first >= 0xf0 || first < 0x80 && running == 0)
            {
                throw new InvalidDataException(LanguageCatalog.Get("MidiMissingStatus"));
            }
            if (first >= 0x80)
            {
                running = first;
                first = input.ReadDataByte();
            }
            var kind = running >> 4;
            if (kind is 0xc or 0xd)
            {
                continue;
            }
            var velocity = input.ReadDataByte();
            var key = (Channel: running & 15, Pitch: (int)first);
            if (kind == 9 && velocity > 0)
            {
                if (!active.TryGetValue(key, out var starts))
                {
                    starts = new();
                    active.Add(key, starts);
                }
                starts.Enqueue((tick, velocity));
            }
            else if (kind is 8 or 9 && active.TryGetValue(key, out var pending) && pending.TryDequeue(out var start))
            {
                Notes.Add((start.Tick, tick, index, first, start.Velocity, key.Channel + 1));
            }
        }
        foreach (var (key, starts) in active)
        {
            foreach (var start in starts)
            {
                Notes.Add((start.Tick, tick, index, key.Pitch, start.Velocity, key.Channel + 1));
            }
        }
        Tracks.Add(new(index, name));
        EndTick = Math.Max(EndTick, tick);
    }
}
