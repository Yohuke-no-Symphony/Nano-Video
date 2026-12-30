using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Assets;

internal sealed class AssetThumbnail : Image
{
    private CancellationTokenSource? pending;
    private bool inView;

    public AssetThumbnail()
    {
        EffectiveViewportChanged += (_, e) =>
        {
            var visible = e.EffectiveViewport.Intersects(new Rect(Bounds.Size));
            if (inView != visible)
            {
                inView = visible;
                _ = LoadAsync();
            }
        };
    }

    public int DecodeWidth { get; set; } = 128;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DataContextProperty || change.Property == IsVisibleProperty)
        {
            _ = LoadAsync();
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
        pending?.Cancel();
        pending = null;
        var previous = Source as Bitmap;
        Source = null;
        previous?.Dispose();
    }

    private async Task LoadAsync()
    {
        Clear();
        if (!inView || !this.IsAttachedToVisualTree() || !IsEffectivelyVisible)
        {
            return;
        }
        ToolTip.SetTip(this, null);
        using var request = pending = new();
        var width = DecodeWidth;
        var data = DataContext;
        try
        {
            var bitmap = await Task.Run(async () =>
            {
                if (data is AssetTreeRow { ShowImage: true, FilePath: { } path })
                {
                    using var stream = File.OpenRead(path);
                    return Bitmap.DecodeToWidth(stream, width);
                }
                if (data is AssetChoice { Preview: { } preview })
                {
                    var bytes = await preview(width, request.Token).ConfigureAwait(false);
                    request.Token.ThrowIfCancellationRequested();
                    using var stream = new MemoryStream(bytes, false);
                    return new Bitmap(stream);
                }
                return null;
            }, request.Token);
            if (pending == request)
            {
                Source = bitmap;
            }
            else
            {
                bitmap?.Dispose();
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            // A broken file must leave its type icon and the replacement picker usable.
            if (pending == request)
            {
                ToolTip.SetTip(this, $"{UiLanguage.Get("InspectorNoPreview")} · {error.Message}");
            }
        }
        finally
        {
            if (pending == request)
            {
                pending = null;
            }
        }
    }
}
