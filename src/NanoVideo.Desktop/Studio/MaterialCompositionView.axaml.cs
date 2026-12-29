using Avalonia.Controls;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Timeline;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class MaterialCompositionView : UserControl
{
    public MaterialCompositionView(SkiaFrameView preview, PlaybackViewModel transport)
    {
        InitializeComponent();
        DataContext = transport;
        var mirror = preview.CreateMirror();
        mirror.Name = "MaterialComposition";
        Layers.Children.Insert(0, mirror);
    }
}
