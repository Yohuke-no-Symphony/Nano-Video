namespace NanoVideo.Media.Tests;

public sealed class EventScoreTests
{
    [Fact]
    public async Task ScoreTimingUsesSourceOffsetAndMeterWithoutMovingNotes()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(root.FullName, "events.json");
            File.WriteAllText(path, """
                {"duration":8,"offset":0.25,"bpm":90,"beatsPerBar":3,"bars":4,
                 "tracks":[{"name":"入口","notes":[[0.5,1.0,65,127]]}]}
                """);
            var score = await EventScore.LoadAsync(path);
            Assert.Equal(new[] { .25, 2.25, 4.25, 6.25 }, score.Bars);
            Assert.Equal(.5, Assert.Single(score.Notes).Start);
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
