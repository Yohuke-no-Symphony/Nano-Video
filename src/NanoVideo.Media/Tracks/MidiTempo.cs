using NanoVideo.Core.Projects;

namespace NanoVideo.Media;

public sealed record MidiTempo(long Tick, VideoTime Time, int MicrosecondsPerQuarter)
{
    public double Bpm => 60000000d / MicrosecondsPerQuarter;
}
