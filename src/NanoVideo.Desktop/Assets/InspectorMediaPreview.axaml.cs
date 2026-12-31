using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Source;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Media;

namespace NanoVideo.Desktop.Assets;

internal sealed partial class InspectorMediaPreview : UserControl
{
    internal StackPanel Metadata { get; } = WorkbenchTemplates.FieldGroup(compact: true);
    private SourcePreviewViewModel? source;
    private SourceScope? scope;
    private WriteableBitmap? bitmap;
    internal event Action<string, string?>? Failed;

    public InspectorMediaPreview(ProjectFile file, ProjectAsset asset, HardwareMode mode)
    {
        InitializeComponent();
        Name = "InspectorMediaPreview";
        Tag = asset.Id;
        Height = asset.Kind switch
        {
            AssetKind.Image => 176,
            AssetKind.Video => 208,
            _ => 164
        };
        MediaPreviewTransport.DataContext = null;
        _ = new InspectorVisibility(this, visible =>
        {
            if (!visible)
            {
                Release();
            }
            else if (source is null && bitmap is null && !Status.IsVisible)
            {
                _ = LoadAsync(file, asset, mode);
            }
        });
        DetachedFromVisualTree += (_, _) => Metadata.Children.Clear();
    }

    private void Release()
    {
        if (MediaPreviewTransport.DataContext is InspectorMediaPlayback playback)
        {
            playback.Dispose();
        }
        MediaPreviewTransport.DataContext = null;
        scope?.Dispose();
        scope = null;
        ScopeHost.Content = null;
        source?.Dispose();
        source = null;
        ShowFrame(null);
        Status.IsVisible = false;
    }

    private async Task LoadAsync(ProjectFile file, ProjectAsset asset, HardwareMode mode)
    {
        var current = source = new SourcePreviewViewModel();
        current.FrameReady += ShowFrame;
        current.Feedback += (_, _, message, stack) => Report(message, stack);
        try
        {
            await current.OpenAsync(file, asset, mode);
            if (source != current || current.Player is not { } player)
            {
                return;
            }
            Metadata.Children.Clear();
            if (current.HasPicture)
            {
                Metadata.Children.Add(new InspectorRow(UiLanguage.Resource("InspectorSize"), $"{player.Width} × {player.Height}"));
                Status.IsVisible = bitmap is null;
            }
            if (current.IsImage)
            {
                // The view owns the copied still. Release the decoder and its source pixels immediately.
                current.FrameReady -= ShowFrame;
                current.Dispose();
                source = null;
                return;
            }
            Metadata.Children.Add(new InspectorRow(UiLanguage.Resource("SequenceDuration"), current.Duration.Format()));
            if (player.HasAudio)
            {
                Metadata.Children.Add(InspectorRow.Description(UiLanguage.Resource("AssetAudio")));
            }
            if (player.Score is { } score)
            {
                Metadata.Children.Add(InspectorRow.Description(UiLanguage.Resource("InspectorMidiNotes", score.Notes.Length)));
            }
            var playback = new InspectorMediaPlayback(current);
            MediaPreviewTransport.DataContext = playback;
            if (!current.HasPicture)
            {
                var view = scope = new SourceScope();
                view.Failed += message => Report(message, null);
                view.SeekRequested += time => playback.Position = time;
                view.RangeRequested += (start, end) => view.SetRange(start, end, false);
                current.PlayheadChanged += () => view.SetPlayhead(current.Position, 0, current.Duration);
                ScopeHost.Content = view;
                view.Show(player);
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Report(error.Message, error.StackTrace);
        }

        void Report(string message, string? stack)
        {
            if (source == current)
            {
                Status.IsVisible = true;
                Failed?.Invoke(message, stack);
            }
        }
    }

    private void ShowFrame(VideoFrame? frame)
    {
        if (frame is null || bitmap?.PixelSize != new PixelSize(frame.Width, frame.Height))
        {
            Frame.Source = null;
            Frame.IsVisible = false;
            bitmap?.Dispose();
            bitmap = null;
        }
        if (frame is null)
        {
            return;
        }
        bitmap ??= new(new(frame.Width, frame.Height), new(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using (var buffer = bitmap.Lock())
        {
            var stride = frame.Width * 4;
            if (buffer.RowBytes == stride)
            {
                Marshal.Copy(frame.Bgra, 0, buffer.Address, stride * frame.Height);
            }
            else
            {
                for (var y = 0; y < frame.Height; y++)
                {
                    Marshal.Copy(frame.Bgra, y * stride, buffer.Address + y * buffer.RowBytes, stride);
                }
            }
        }
        Frame.Source = bitmap;
        Frame.IsVisible = true;
        Status.IsVisible = false;
        Frame.InvalidateVisual();
    }
}
