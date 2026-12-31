using NanoVideo.Core.Projects;

namespace NanoVideo.Media;

public sealed record MidiBar(VideoTime Time, int Number, int Numerator, int Denominator);
