using VisualMusic.Core.Frames;
using VisualMusic.Core.Projects;
using VisualMusic.Media;
using VisualMusic.Rendering.Effects;

namespace VisualMusic.Desktop.Playback;

internal sealed class ScorePerformance
{
    private readonly double[] endTimes;

    private ScorePerformance(ProjectAsset asset, MarchScore score)
    {
        Score = score;
        Groups = InstrumentGroups.March(score.TrackNames, asset.MarchGroups);
        Layout = NoteLayout.Create(score.Notes, Groups, false);
        SuiteGroups = InstrumentGroups.Suite(score.TrackNames, asset.SuiteGroups);
        SuiteLayout = NoteLayout.Create(score.Notes, SuiteGroups, true);
        endTimes = new double[score.Notes.Length];
        for (var i = 0; i < endTimes.Length; i++)
        {
            endTimes[i] = Math.Max(i > 0 ? endTimes[i - 1] : double.NegativeInfinity, score.Notes[i].End);
        }
    }

    public MarchScore Score { get; }
    public int[] Groups { get; }
    public int[] SuiteGroups { get; }
    public NoteLayout SuiteLayout { get; }
    public NoteLayout Layout { get; }

    public static ScorePerformance FromMidi(ProjectAsset asset, MidiSource source)
    {
        return new(asset, new(source.Notes.ToArray(), source.Bars.Select(b => b.Time).ToArray(),
            source.Tracks.Select(t => t.Name).ToArray(), source.DurationSeconds + source.OffsetSeconds));
    }

    public static ScorePerformance FromEvents(ProjectAsset asset, string path)
    {
        var score = MarchScore.Load(path);
        var offset = asset.OffsetSeconds;
        return new(asset, offset == 0 ? score : new(score.Notes.Select(n => n with
        {
            Start = n.Start + offset,
            End = n.End + offset
        }).ToArray(), score.Bars.Select(time => time + offset).ToArray(), score.TrackNames, score.DurationSeconds + offset));
    }

    public NoteEvent[] Query(double start, double end)
    {
        var left = 0;
        var right = endTimes.Length;
        while (left < right)
        {
            var mid = left + (right - left) / 2;
            if (endTimes[mid] <= start)
            {
                left = mid + 1;
            }
            else
            {
                right = mid;
            }
        }
        var notes = new List<NoteEvent>();
        for (var i = left; i < Score.Notes.Length && Score.Notes[i].Start < end; i++)
        {
            if (Score.Notes[i].End > start)
            {
                notes.Add(Score.Notes[i]);
            }
        }
        return notes.ToArray();
    }
}
