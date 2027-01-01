using NanoVideo.Core.Projects;

namespace NanoVideo.Media.Tests;

public sealed class EventScoreTests
{
    [Fact]
    public async Task ScoreTimingUsesSourceOffsetAndMeterWithoutMovingNotes()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(root.FullName, "events.nvasset");
            File.WriteAllText(path, """{"TypeId":"NanoVideo.EventScore","Data":{"DurationSeconds":8,"TrackNames":["入口"],"Notes":[{"Start":0.5,"End":1.0,"Track":0,"Pitch":65,"Velocity":1.0}],"BarCount":4,"Tempos":[{"Tick":0,"MicrosecondsPerQuarter":666666.6666666666}],"Meters":[{"Tick":0,"Numerator":3,"Denominator":4}],"OffsetSeconds":0.25}}""");
            var score = await EventScore.LoadAsync(path);
            Assert.Equal(new VideoTime[] { .25, 2.25, 4.25, 6.25 }, score.Bars);
            Assert.Equal(.5, Assert.Single(score.Notes).Start.TotalSeconds);
            Assert.Equal(new MidiPosition(0, 0, 90, 3, 4), score.PositionAt(.2));
            Assert.Equal(new MidiPosition(1, 1, 90, 3, 4), score.PositionAt(.25));
            Assert.Equal(new MidiPosition(2, 1, 90, 3, 4), score.PositionAt(2.25));
            Assert.Equal(65, Assert.Single(score.LowPitches));
            Assert.Equal(65, Assert.Single(score.HighPitches));
        }
        finally
        {
            root.Delete(true);
        }
    }
}
