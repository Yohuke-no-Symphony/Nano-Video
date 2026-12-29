using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace NanoVideo.Desktop.Assets;

internal sealed class AssetThumbnail : Image
{
    private int generation;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DataContextProperty || change.Property == IsVisibleProperty)
        {
            _ = LoadAsync();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _ = LoadAsync();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Clear();
    }

    private void Clear()
    {
        generation++;
        var previous = Source as Bitmap;
        Source = null;
        previous?.Dispose();
    }

    private async Task LoadAsync()
    {
        Clear();
        if (!this.IsAttachedToVisualTree() || !IsVisible || DataContext is not AssetTreeRow { ShowImage: true, FilePath: { } path })
        {
            return;
        }
        var current = generation;
        try
        {
            var bitmap = await Task.Run(() =>
            {
                using var stream = File.OpenRead(path);
                return Bitmap.DecodeToWidth(stream, 128);
            });
            if (current == generation)
            {
                Source = bitmap;
            }
            else
            {
                bitmap.Dispose();
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // 无法解码的媒体仍可通过原有类型图标选取及重新定位。
        }
    }
}
