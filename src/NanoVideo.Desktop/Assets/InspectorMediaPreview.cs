using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Source;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Media;

namespace NanoVideo.Desktop.Assets;

internal sealed class InspectorMediaPreview : UserControl
{
    private readonly StackPanel fields = new() { Spacing = 5 };
    private CancellationTokenSource? request;
    private SourcePlayer? source;
    private SourceScope? scope;
    private WriteableBitmap? bitmap;

    public InspectorMediaPreview(ProjectFile file, ProjectAsset asset, HardwareMode mode)
    {
        Name = "InspectorMediaPreview";
        Tag = asset.Id;
        Content = fields;
        AttachedToVisualTree += (_, _) => _ = LoadAsync(file, asset, mode);
        DetachedFromVisualTree += (_, _) =>
        {
            request?.Cancel();
            request = null;
            fields.Children.Clear();
            bitmap?.Dispose();
            bitmap = null;
            scope?.Dispose();
            scope = null;
            source?.Dispose();
            source = null;
        };
    }

    private async Task LoadAsync(ProjectFile file, ProjectAsset asset, HardwareMode mode)
    {
        using var pending = request = new();
        SourcePlayer? player = null;
        try
        {
            player = await SourcePlayer.OpenAsync(file, asset, mode, pending.Token);
            pending.Token.ThrowIfCancellationRequested();
            if (asset.Kind is AssetKind.Video or AssetKind.Image)
            {
                var frame = await player.GetFrameAsync(0, pending.Token);
                pending.Token.ThrowIfCancellationRequested();
                if (frame is not null)
                {
                    bitmap = new(new(frame.Width, frame.Height), new(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
                    using (var buffer = bitmap.Lock())
                    {
                        for (var y = 0; y < frame.Height; y++)
                        {
                            Marshal.Copy(frame.Bgra, y * frame.Width * 4, buffer.Address + y * buffer.RowBytes, frame.Width * 4);
                        }
                    }
                    fields.Children.Add(new Image { Source = bitmap, Stretch = Stretch.Uniform, MaxHeight = 176 });
                }
                fields.Children.Add(new InspectorRow(UiLanguage.Resource("InspectorSize"), $"{player.Width} × {player.Height}"));
            }
            else
            {
                scope = new SourceScope { IsHitTestVisible = false, Height = 132 };
                scope.Failed += message => fields.Children.Add(InspectorRow.Description(message));
                fields.Children.Add(scope);
                scope.Show(player);
                source = player;
            }
            if (asset.Kind != AssetKind.Image)
            {
                fields.Children.Add(new InspectorRow(UiLanguage.Resource("SequenceDuration"), $"{player.DurationSeconds:0.###} s"));
            }
            if (player.HasAudio)
            {
                fields.Children.Add(InspectorRow.Description(UiLanguage.Resource("AssetAudio")));
            }
            if (player.Score is { } score)
            {
                fields.Children.Add(InspectorRow.Description(UiLanguage.Resource("InspectorMidiNotes", score.Notes.Length)));
            }
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            if (request == pending)
            {
                fields.Children.Add(InspectorRow.Description(error.Message));
            }
        }
        finally
        {
            if (request == pending)
            {
                request = null;
            }
            if (player != source)
            {
                player?.Dispose();
            }
        }
    }
}
