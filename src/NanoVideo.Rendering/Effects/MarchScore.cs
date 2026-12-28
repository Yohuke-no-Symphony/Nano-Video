using System.Text.Json;
using NanoVideo.Core.Frames;
using NanoVideo.Localization;

namespace NanoVideo.Rendering.Effects;

/// <summary>读取按秒计时、各轨独立存放事件的横条谱。保留引奏和尾音原有时间。</summary>
public sealed record MarchScore(NoteEvent[] Notes, double[] Bars, string[] TrackNames, double DurationSeconds)
{
    public int[] LowPitches { get; } = PitchBounds(Notes, TrackNames.Length, true);
    public int[] HighPitches { get; } = PitchBounds(Notes, TrackNames.Length, false);

    public static MarchScore Load(string path)
    {
        if (Directory.Exists(path))
        {
            path = Path.Combine(path, "score.json");
        }
        using var stream = File.OpenRead(path);
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        var duration = root.GetProperty("duration").GetDouble();
        var bpm = root.GetProperty("bpm").GetDouble();
        var beats = root.GetProperty("beatsPerBar").GetInt32();
        var count = root.GetProperty("bars").GetInt32();
        var offset = root.TryGetProperty("offset", out var origin) ? origin.GetDouble() : 0;
        if (!double.IsFinite(duration) || duration <= 0 || !double.IsFinite(bpm) || bpm <= 0 ||
            beats <= 0 || count <= 0 || !double.IsFinite(offset))
        {
            throw new InvalidDataException(LanguageCatalog.Get("MarchInvalidTiming"));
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
                if (values.GetArrayLength() != 4)
                {
                    throw new InvalidDataException(LanguageCatalog.Format("MarchIncompleteNote", index + 1));
                }
                var start = values[0].GetDouble();
                var end = values[1].GetDouble();
                var pitch = values[2].GetInt32();
                var velocity = values[3].GetSingle();
                if (start < 0 || end <= start || end > duration || pitch is < 0 or > 127 || velocity is < 0 or > 127)
                {
                    throw new InvalidDataException(LanguageCatalog.Format("MarchInvalidNote", index + 1, start));
                }
                notes.Add(new(start, end, index, pitch, velocity / 127));
            }
        }
        return new(notes.OrderBy(note => note.Start).ToArray(), bars, names.ToArray(), duration);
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
