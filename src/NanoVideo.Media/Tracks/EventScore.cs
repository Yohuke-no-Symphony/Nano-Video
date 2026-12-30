using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Media;

/// <summary>Notes and beats indexed by source time for standard MIDI and JSON scores.</summary>
public sealed record EventScore(NoteEvent[] Notes, double[] Bars, string[] TrackNames, double DurationSeconds)
{
    public int[] LowPitches { get; } = PitchBounds(Notes, TrackNames.Length, true);
    public int[] HighPitches { get; } = PitchBounds(Notes, TrackNames.Length, false);

    private readonly Lazy<string[]> trackKeys = new(() => IdentifyTracks(Notes, TrackNames.Length));
    public string[] TrackKeys => trackKeys.Value;

    // Identify tracks by their source notes so renaming and reordering preserve identity. Keep the fingerprint across trims and merges.
    private static string[] IdentifyTracks(NoteEvent[] notes, int count)
    {
        var keys = new string[count];
        Array.Fill(keys, string.Empty);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> data = stackalloc byte[24];
        foreach (var track in notes.GroupBy(note => note.Track))
        {
            foreach (var note in track)
            {
                BinaryPrimitives.WriteDoubleLittleEndian(data, note.Start);
                BinaryPrimitives.WriteDoubleLittleEndian(data[8..], note.End);
                BinaryPrimitives.WriteInt32LittleEndian(data[16..], note.Pitch);
                BinaryPrimitives.WriteSingleLittleEndian(data[20..], note.Velocity);
                hash.AppendData(data);
            }
            keys[track.Key] = Convert.ToHexString(hash.GetHashAndReset());
        }
        return keys;
    }

    private Func<double, MidiPosition>? Position { get; init; }

    public MidiPosition? PositionAt(double seconds)
    {
        if (!double.IsFinite(seconds))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds));
        }
        return Position?.Invoke(seconds);
    }

    public static EventScore FromMidi(MidiSource source) => new(source.Notes.ToArray(),
        source.Bars.Select(bar => bar.Time).ToArray(), source.Tracks.Select(track => track.Name).ToArray(),
        source.DurationSeconds + source.OffsetSeconds)
    {
        Position = source.PositionAt
    };

    public static async Task<EventScore> LoadAsync(string path, CancellationToken token = default)
    {
        if (Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase))
        {
            return await Task.Run(() => Load(path), token).ConfigureAwait(false);
        }
        return FromMidi(await MidiSource.LoadAsync(path, token: token).ConfigureAwait(false));
    }

    public static EventScore Load(string path)
    {
        using var stream = File.OpenRead(path);
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        if (!EventScoreFormat.Matches(root))
        {
            throw new InvalidDataException(LanguageCatalog.Get("EventScoreInvalidTiming"));
        }
        var duration = root.GetProperty("duration").GetDouble();
        var bpm = root.GetProperty("bpm").GetDouble();
        var beats = root.GetProperty("beatsPerBar").GetInt32();
        var count = root.GetProperty("bars").GetInt32();
        var offset = root.TryGetProperty("offset", out var origin) ? origin.GetDouble() : 0;
        if (!double.IsFinite(offset + (count - 1) * (60d * beats / bpm)))
        {
            throw new InvalidDataException(LanguageCatalog.Get("EventScoreInvalidTiming"));
        }
        var bars = Enumerable.Range(0, count).Select(i => offset + i * (60d * beats / bpm)).ToArray();
        var notes = new List<NoteEvent>();
        var names = new List<string>();
        foreach (var track in root.GetProperty("tracks").EnumerateArray())
        {
            var index = names.Count;
            names.Add(track.GetProperty("name").GetString() ?? string.Empty);
            foreach (var values in track.GetProperty("notes").EnumerateArray())
            {
                if (values.ValueKind != JsonValueKind.Array || values.GetArrayLength() != 4 ||
                    values.EnumerateArray().Any(value => value.ValueKind != JsonValueKind.Number) ||
                    !values[2].TryGetInt32(out var pitch))
                {
                    throw new InvalidDataException(LanguageCatalog.Format("EventScoreIncompleteNote", index + 1));
                }
                var start = values[0].GetDouble();
                var end = values[1].GetDouble();
                var velocity = values[3].GetSingle();
                if (start < 0 || end <= start || end > duration || pitch is < 0 or > 127 || velocity is < 0 or > 127)
                {
                    throw new InvalidDataException(LanguageCatalog.Format("EventScoreInvalidNote", index + 1, start));
                }
                notes.Add(new(start, end, index, pitch, velocity / 127));
            }
        }
        return new(notes.OrderBy(note => note.Start).ToArray(), bars, names.ToArray(), duration)
        {
            Position = seconds =>
            {
                if (seconds < offset)
                {
                    return new(0, 0, bpm, beats, 4);
                }
                var elapsed = (seconds - offset) * bpm / 60;
                var index = checked((long)Math.Floor(Math.BitIncrement(elapsed)));
                return new(checked((int)(index / beats) + 1), (int)(index % beats) + 1, bpm, beats, 4);
            }
        };
    }

    private static int[] PitchBounds(NoteEvent[] events, int count, bool low)
    {
        var result = Enumerable.Repeat(low ? 127 : 0, count).ToArray();
        foreach (var note in events)
        {
            result[note.Track] = low
                ? Math.Min(result[note.Track], note.Pitch)
                : Math.Max(result[note.Track], note.Pitch);
        }
        return result;
    }
}
