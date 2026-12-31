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

internal sealed partial class InspectorMediaPreview : UserControl
{
    internal StackPanel Metadata { get; } = WorkbenchTemplates.FieldGroup(compact: true);
    private CancellationTokenSource? request;
    private SourcePlayer? source;
    private SourceScope? scope;
    private WriteableBitmap? bitmap;
    internal event Action<string, string?>? Failed;

    public InspectorMediaPreview(ProjectFile file, ProjectAsset asset, HardwareMode mode)
    {
        InitializeComponent();
        Name = "InspectorMediaPreview";
        Tag = asset.Id;
        Height = asset.Kind is AssetKind.Image or AssetKind.Video ? 176 : 132;
        AttachedToVisualTree += (_, _) => _ = LoadAsync(file, asset, mode);
        DetachedFromVisualTree += (_, _) =>
        {
            request?.Cancel();
            request = null;
            Frame.Source = null;
            Frame.IsVisible = false;
            ScopeHost.Content = null;
            Status.IsVisible = false;
            Metadata.Children.Clear();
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
                Metadata.Children.Add(new InspectorRow(UiLanguage.Resource("InspectorSize"), $"{player.Width} × {player.Height}"));
            }
            if (asset.Kind != AssetKind.Image)
            {
                Metadata.Children.Add(new InspectorRow(UiLanguage.Resource("SequenceDuration"), VideoTime.FromSeconds(player.DurationSeconds).Format()));
            }
            if (player.HasAudio)
            {
                Metadata.Children.Add(InspectorRow.Description(UiLanguage.Resource("AssetAudio")));
            }
            if (player.Score is { } score)
            {
                Metadata.Children.Add(InspectorRow.Description(UiLanguage.Resource("InspectorMidiNotes", score.Notes.Length)));
            }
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
                    Frame.Source = bitmap;
                    Frame.IsVisible = true;
                }
                else
                {
                    UiLanguage.Bind(Status, TextBlock.TextProperty, "InspectorNoPreview");
                    Status.IsVisible = true;
                }
            }
            else
            {
                scope = new SourceScope { IsHitTestVisible = false };
                scope.Failed += message => Failed?.Invoke(message, null);
                ScopeHost.Content = scope;
                scope.Show(player);
                source = player;
            }
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            if (request == pending)
            {
                Failed?.Invoke(error.Message, error.StackTrace);
                UiLanguage.Bind(Status, TextBlock.TextProperty, "InspectorNoPreview");
                Status.IsVisible = true;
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
