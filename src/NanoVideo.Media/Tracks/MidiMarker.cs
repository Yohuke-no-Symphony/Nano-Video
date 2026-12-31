using NanoVideo.Core.Projects;

namespace NanoVideo.Media;

public sealed record MidiMarker(VideoTime Time, string Text, int Track);
