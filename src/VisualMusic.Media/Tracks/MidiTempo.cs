namespace VisualMusic.Media;

public sealed record MidiTempo(long Tick, double Time, int MicrosecondsPerQuarter)
{
    public double Bpm => 60000000d / MicrosecondsPerQuarter;
}
