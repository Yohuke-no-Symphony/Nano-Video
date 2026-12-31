using Avalonia;
using NanoVideo.Core.Projects;
using SkiaSharp;

namespace NanoVideo.Desktop.Rigs;

internal interface IRigPreview
{
    bool IsDisposed { get; }
    RigBinding? Binding { get; }
    RigFrame? Frame { get; }
    IReadOnlyDictionary<Guid, SKImage> Textures { get; }
    double PreviewZoom { get; set; }
    Vector PreviewOffset { get; set; }
    bool Skeleton { get; }
    bool ShowMask { get; }
    bool HasMask { get; }
    Guid HighlightedBone { get; }
    double BoneWeight(Guid id);
    event Action? Redraw;

    Matrix PreviewMatrix(Size size)
    {
        if (Binding?.Asset is not { } asset)
        {
            return default;
        }
        var scale = PreviewZoom * Math.Min((size.Width - 8) / asset.Width, (size.Height - 8) / asset.Height);
        return Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(
            (size.Width - scale * asset.Width) / 2 + PreviewOffset.X,
            (size.Height - scale * asset.Height) / 2 + PreviewOffset.Y);
    }
}
