using VisualMusic.Core.Frames;

namespace VisualMusic.Graph;

public sealed class ScoreEvaluator : IFrameEvaluator
{
    private readonly NoteEvent[] notes;
    private readonly float pixelsPerSecond;
    private readonly float playhead;
    private readonly float rowHeight;

    public ScoreEvaluator(IEnumerable<NoteEvent> notes, float pixelsPerSecond, float playhead, float rowHeight)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixelsPerSecond);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rowHeight);
        this.notes = notes.OrderBy(note => note.Start).ToArray();
        this.pixelsPerSecond = pixelsPerSecond;
        this.playhead = playhead;
        this.rowHeight = rowHeight;
    }

    public IReadOnlyList<DrawCommand> Evaluate(FrameContext frame)
    {
        var time = frame.TimeSeconds;
        return notes.Select(note => new DrawCommand(
            playhead + (float)((note.Start - time) * pixelsPerSecond),
            note.Track * rowHeight,
            (float)((note.End - note.Start) * pixelsPerSecond),
            rowHeight,
            note.IsActive(time) ? 0xFFFFE040u : 0xFF00DCFFu)).ToArray();
    }
}
