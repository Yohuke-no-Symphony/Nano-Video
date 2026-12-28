using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Frames;

public readonly record struct FrameAnchor(float X, float Y)
{
    // 旧绘图脚本依赖 float 坐标，向量端口可以直接接收整个焦点。
    public static implicit operator Vector2(FrameAnchor value) => new(value.X, value.Y);
}
