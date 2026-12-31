using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Assets;

internal sealed class AssetThumbnail : Image
{
    private readonly PreviewBitmap bitmap = new();
    private bool inView;

    public AssetThumbnail()
    {
        EffectiveViewportChanged += (_, e) =>
        {
            var visible = e.EffectiveViewport.Intersects(new Rect(Bounds.Size));
            if (inView != visible)
            {
                inView = visible;
                Load();
            }
        };
    }

    public int DecodeWidth { get; set; } = 128;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DataContextProperty || change.Property == IsVisibleProperty)
        {
            Load();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        inView = false;
        Clear();
    }

    private void Clear()
    {
        Source = null;
        bitmap.Clear();
    }

    private void Load()
    {
        Clear();
        if (!inView || !this.IsAttachedToVisualTree() || !IsEffectivelyVisible)
        {
            return;
        }
        ToolTip.SetTip(this, null);
        var preview = DataContext switch
        {
            AssetTreeRow row => row.Preview,
            AssetChoice choice => choice.Preview,
            _ => null
        };
        if (preview is null)
        {
            return;
        }
        _ = bitmap.LoadAsync(preview, DecodeWidth, image => Source = image,
            error => ToolTip.SetTip(this, $"{UiLanguage.Get("InspectorNoPreview")} · {error.Message}"));
    }
}
