namespace VisualMusic.Core.Frames;

public interface IFrameEvaluator
{
    IReadOnlyList<DrawCommand> Evaluate(FrameContext frame);
}
