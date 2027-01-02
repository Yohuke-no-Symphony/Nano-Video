using System.Diagnostics;
using NanoVideo.Desktop.Rendering;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class PlaybackRedrawTests
{
    [Fact]
    public void MissingCanvasCanRetryAndMeasuredLeadNeverExceedsOneRefresh()
    {
        var redraw = new PlaybackRedraw();
        var tick = Stopwatch.Frequency / 1000;
        Assert.True(redraw.Request(7, false, tick));
        redraw.Drawn(null, tick * 2);
        Assert.True(redraw.Request(7, false, tick * 3));
        redraw.Drawn(7, tick * 13);
        Assert.Equal(.005, redraw.Lead(.005));
        Assert.True(redraw.Request(8, false, tick * 14));
        redraw.Drawn(8, tick * 15);
        Assert.InRange(redraw.Lead(.016), .009, .00999);
        redraw.Reset();
        Assert.Equal(.016, redraw.Lead(.016));
    }

    [Fact]
    public void OneOutstandingRefreshPerSlotAndRetryWhenAnEarlyDrawMissesItsTarget()
    {
        var redraw = new PlaybackRedraw();
        Assert.True(redraw.Request(8, false, 1));
        Assert.False(redraw.Request(8, false, 2));
        redraw.Drawn(8, 3);
        Assert.False(redraw.Request(8, false, 4));
        Assert.True(redraw.Request(8, true, 5));
        Assert.False(redraw.Request(8, true, 6));
        redraw.Drawn(8, 7);
        Assert.True(redraw.Request(9, false, 8));
        redraw.Drawn(10, 9);
        Assert.False(redraw.Request(10, false, 10));
    }

    [Fact]
    public void MissedCallbacksCannotStrandTheNextSlotOrAdvanceAMirror()
    {
        var main = new PlaybackRedraw();
        var mirror = new PlaybackRedraw();
        Assert.True(main.Request(1, true, 10));
        Assert.True(main.Request(2, false, 11));
        main.Drawn(2, 12);
        Assert.False(main.Request(2, false, 13));
        Assert.True(mirror.Request(2, false, 14));
        Assert.True(main.Request(2, true, 15));
        main.Reset();
        Assert.True(main.Request(2, false, 16));
    }
}
