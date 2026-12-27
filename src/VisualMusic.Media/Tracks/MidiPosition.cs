namespace VisualMusic.Media;

public sealed record MidiPosition(int Bar, int Beat, double Bpm, int Numerator, int Denominator);
