using Avalonia.Controls;
using Avalonia.Media;

namespace NanoVideo.Desktop.Timeline;

// Keep the moving values and key indicators independent of tracks, waveforms and curves.
internal sealed class TimelineChannelValues(TimelineBoard board) : Control
{
    public override void Render(DrawingContext context) => board.DrawChannelValues(context);
}
