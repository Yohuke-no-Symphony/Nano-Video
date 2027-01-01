using System.Diagnostics;
using Avalonia;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;

namespace NanoVideo.Desktop.Ui.Tests;

// Recorded immediately after the cursor geometry. Only the compositor writes the final timestamp.
internal sealed class PlaybackPointerSample(int round, int move, long scheduled) : ICustomDrawOperation
{
    private long drawn;

    internal int Round { get; } = round;
    internal int Move { get; } = move;
    internal long Scheduled { get; } = scheduled;
    internal long Posted { get; set; }
    internal long Started { get; set; }
    internal long Processed { get; set; }
    internal long ReleaseStarted { get; set; }
    internal long ReleaseFinished { get; set; }
    internal long Recorded { get; set; }
    internal long Drawn => Volatile.Read(ref drawn);
    internal double Position { get; set; }

    public Rect Bounds => new(-1, 0, 2, 10);
    public bool HitTest(Point point) => false;
    public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);

    public void Render(ImmediateDrawingContext context) =>
        Interlocked.CompareExchange(ref drawn, Stopwatch.GetTimestamp(), 0);

    public void Dispose()
    {
    }
}
