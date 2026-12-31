using NanoVideo.Core.Projects;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Frames;
using NanoVideo.Localization;

namespace NanoVideo.Media;

/// <summary>Notes and beats indexed by source time for standard MIDI and editable event scores.</summary>
public sealed record EventScore(NoteEvent[] Notes, VideoTime[] Bars, string[] TrackNames, VideoTime DurationSeconds)
{
    public int[] LowPitches { get; } = PitchBounds(Notes, TrackNames.Length, true);
    public int[] HighPitches { get; } = PitchBounds(Notes, TrackNames.Length, false);

    private readonly Lazy<string[]> trackKeys = new(() => IdentifyTracks(Notes, TrackNames.Length));
    private string[]? OriginalKeys { get; init; }
    public string[] TrackKeys => OriginalKeys ?? trackKeys.Value;
    public int[] Channels { get; init; } = [];
    public EventMarker[] Markers { get; init; } = [];
    public IEnumerable<VideoTime> BeatTimes { get; init; } = [];

    // Identify tracks by their source notes so renaming and reordering preserve identity. Keep the fingerprint across trims and merges.
    internal static string[] IdentifyTracks(NoteEvent[] notes, int count)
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

    private Func<VideoTime, MidiPosition>? Position { get; init; }

    public MidiPosition? PositionAt(VideoTime seconds)
    {
        if (!double.IsFinite(seconds))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds));
        }
        return Position?.Invoke(seconds);
    }

    public static EventScore FromMidi(MidiSource source) =>
        new([.. source.Notes], [.. source.Bars.Select(b => b.Time)], [.. source.Tracks.Select(t => t.Name)],
            source.DurationSeconds)
        {
            Position = source.PositionAt,
            BeatTimes = source.BeatTimes,
            Channels = [.. source.NoteChannels],
            Markers = [.. source.Markers.Select(m => new EventMarker(m.Time, m.Text, m.Track))]
        };

    public static EventScore FromAsset(EventScoreAsset asset)
    {
        asset.Validate();
        var clock = new ScoreTiming(asset.Division, asset.OffsetSeconds, asset.Tempos, asset.Meters);
        var end = clock.TickAt(asset.DurationSeconds);
        var bars = clock.Grid(end, true, asset.BarCount).Select(bar => bar.Time).ToArray();
        var indices = Enumerable.Range(0, asset.Notes.Length).OrderBy(i => asset.Notes[i].Start).ToArray();
        return new([.. indices.Select(i => asset.Notes[i])], bars, asset.TrackNames, asset.DurationSeconds)
        {
            Position = clock.PositionAt,
            BeatTimes = clock.Grid(end, false).Select(beat => beat.Time).Where(t => t >= 0),
            Channels = asset.Channels.Length == 0 ? [] : [.. indices.Select(i => asset.Channels[i])],
            Markers = asset.Markers,
            OriginalKeys = asset.TrackKeys.Length == 0 ? null : asset.TrackKeys
        };
    }

    public static async Task<EventScore> LoadAsync(string path, CancellationToken token = default) =>
        FromAsset(await ReadAssetAsync(path, token).ConfigureAwait(false));

    internal static async Task<EventScoreAsset> ReadAssetAsync(string path, CancellationToken token)
    {
        if (Path.GetExtension(path).Equals(".nvasset", StringComparison.OrdinalIgnoreCase))
        {
            await using var stream = File.OpenRead(path);
            var document = await JsonSerializer.DeserializeAsync<DataAssetDocument>(stream, cancellationToken: token)
                .ConfigureAwait(false);
            if (document?.TypeId != EventScoreAsset.TYPE_ID)
            {
                throw new InvalidDataException(LanguageCatalog.Get("EventScoreInvalidTiming"));
            }
            var asset = document.Read<EventScoreAsset>();
            asset.Validate();
            return asset;
        }
        var source = await MidiSource.LoadAsync(path, token: token).ConfigureAwait(false);
        return source.ToAsset();
    }

    public static EventScore Load(string path) => LoadAsync(path).GetAwaiter().GetResult();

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
