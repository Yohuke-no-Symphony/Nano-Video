namespace VisualMusic.Core.Frames;

/// <summary>当前场景的局部时间和经过镜头变换后的归一化锚点。没有活动场景时 Index 为 -1。</summary>
public sealed record FrameScene(int Index, int Variant, string Title, double ElapsedSeconds, double DurationSeconds,
    float AnchorX, float AnchorY);
