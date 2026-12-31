using System.ComponentModel;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Media;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Source;

internal sealed partial class SourcePreviewView : UserControl, IDisposable
{
    // Eight buttons, gaps, divider and both horizontal margins in the playback row.
    private const int PLAYBACK_CHROME_WIDTH = 8 * 25 + 8 + 9 + 2 * 12;
    private WriteableBitmap? bitmap;
    private Point? pressedAt;
    private PointerPressedEventArgs? dragStart;
    private SourceStreams? dragStreams;
    private readonly HashSet<Key> held = [];

    public SourcePreviewView(SourcePreviewViewModel model)
    {
        Model = model;
        InitializeComponent();
        DataContext = model;
        Model.FrameReady += ShowFrame;
        Model.SourceChanged += ShowSource;
        Model.RangeChanged += ShowRange;
        Model.PlayheadChanged += ShowPosition;
        Model.PropertyChanged += ModelChanged;
        Scope.SeekRequested += Model.Scrub;
        Scope.ScrubCompleted += Model.EndScrub;
        Scope.RangeRequested += Model.SetView;
        Scope.Failed += message =>
        {
            if (Model.Asset is { } asset)
            {
                Model.ReportFailure(asset, message);
            }
        };
        SizeChanged += (_, _) => LayoutTools();
        PictureHost.SizeChanged += (_, _) => SizeGrid();
        ViewportPan.AttachScroll(PictureScroll);
        AddHandler(PointerPressedEvent, Start, RoutingStrategies.Tunnel, true);
        AddHandler(PointerMovedEvent, Drag, RoutingStrategies.Tunnel, true);
        AddHandler(PointerReleasedEvent, (_, _) => pressedAt = null, RoutingStrategies.Tunnel, true);
        AddHandler(KeyDownEvent, KeyPressed, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, (_, e) => held.Remove(e.Key), RoutingStrategies.Tunnel, true);
        LostFocus += (_, _) => held.Clear();
        EffectiveViewportChanged += (_, _) => LayoutTools();
        DetachedFromVisualTree += (_, _) =>
        {
            held.Clear();
            Model.Pause();
            Model.Save();
        };
        ShowSource();
    }

    public event Action<SourcePlacement>? PlacementRequested;
    public event Action<string>? SubclipRequested;
    public event Action<Control>? BrowseRequested;
    public SourcePreviewViewModel Model { get; }

    public void RequestFocus()
    {
        Loaded -= FocusOnLoad;
        if (IsLoaded)
        {
            QueueFocus();
        }
        else
        {
            Loaded += FocusOnLoad;
        }
    }

    private void FocusOnLoad(object? sender, RoutedEventArgs e)
    {
        Loaded -= FocusOnLoad;
        QueueFocus();
    }

    private void QueueFocus() => Dispatcher.UIThread.Post(() =>
    {
        if (IsEffectivelyVisible && IsLoaded)
        {
            Focus();
        }
    }, DispatcherPriority.Input);

    private void ShowSource()
    {
        Grid.SetRow(Scope, Model.IsVideo ? 1 : 0);
        Scope.Height = Model.IsVideo ? 72 : double.NaN;
        Scope.Show(Model.Player);
        // Reserve the longest timestamp once so changing digits cannot move the rail under a drag.
        var stamp = TimelineRange.Format(Model.Duration, microseconds: Model.Asset?.Kind == AssetKind.Audio);
        using var layout = new TextLayout(new string('0', stamp.Length), new(Timecode.FontFamily), Timecode.FontSize, Timecode.Foreground);
        Timecode.Width = Math.Ceiling(layout.Width);
        LayoutTools();
        SizePicture();
    }

    private void LayoutTools()
    {
        var compact = Bounds.Width < Math.Max(333, Timecode.Width + PLAYBACK_CHROME_WIDTH);
        Grid.SetRow(Timecode, compact ? 0 : 1);
        Grid.SetColumn(Scrubber, compact ? 1 : 0);
        Grid.SetColumnSpan(Scrubber, compact ? 1 : 2);
        Grid.SetColumn(PlaybackTools, compact ? 0 : 1);
        Grid.SetColumnSpan(PlaybackTools, compact ? 2 : 1);
        PlaybackTools.HorizontalAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        var compactActions = compact && Model.MultipleStreams;
        Placement.Classes.Set("compact", compactActions);
        NewLayerIcon.IsVisible = compactActions;
        NewLayerText.IsVisible = !compactActions;
        RangeLength.IsVisible = Bounds.Width >= (Model.MultipleStreams ? 412 : 346);
    }

    private void ShowRange() => Scope.SetRange(Model.VisibleStart, Model.VisibleEnd, Model.Spectrum);

    private void ShowPosition()
    {
        Scope.SetPlayhead(Model.Position, Model.Selection?.In ?? 0, Model.Selection?.Out ?? Model.Duration);
        Scrubber.InvalidateVisual();
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Model.Scale))
        {
            SizePicture();
        }
    }

    private void ShowFrame(VideoFrame? frame)
    {
        if (frame is null || bitmap?.PixelSize != new PixelSize(frame.Width, frame.Height))
        {
            Picture.Source = null;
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
        if (Picture.Source is null)
        {
            Picture.Source = bitmap;
            SizePicture();
        }
        Picture.InvalidateVisual();
    }

    private void SizePicture()
    {
        var fit = Model.Scale == 0 || bitmap is null;
        var scale = Model.Scale / (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
        PictureScroll.HorizontalScrollBarVisibility = PictureScroll.VerticalScrollBarVisibility =
            fit ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        PictureHost.Width = fit ? double.NaN : Model.Player!.Width * scale;
        PictureHost.Height = fit ? double.NaN : Model.Player!.Height * scale;
        SizeGrid();
    }

    private void SizeGrid()
    {
        if (bitmap is null)
        {
            return;
        }
        var ratio = Math.Min(PictureHost.Bounds.Width / bitmap.PixelSize.Width, PictureHost.Bounds.Height / bitmap.PixelSize.Height);
        GridBackground.Width = bitmap.PixelSize.Width * ratio;
        GridBackground.Height = bitmap.PixelSize.Height * ratio;
    }

    private void Start(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is not Visual target || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }
        Focus();
        var button = target.GetSelfAndVisualAncestors().OfType<Button>().FirstOrDefault();
        if (button == DragRange || button == UseVideo || button == UseAudio || PictureHost.IsVisualAncestorOf(target))
        {
            dragStreams = button == UseVideo ? SourceStreams.VideoOnly : button == UseAudio ? SourceStreams.AudioOnly :
                button == DragRange ? SourceStreams.All : null;
            dragStart = e;
            pressedAt = e.GetPosition(this);
        }
    }

    private async void Drag(object? sender, PointerEventArgs e)
    {
        if (pressedAt is not { } origin || dragStart is not { } pressed || Model.Asset is not { } asset ||
            Model.Selection is not { } selection || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed ||
            ((Vector)(e.GetPosition(this) - origin)).Length < 5)
        {
            return;
        }
        pressedAt = null;
        dragStart = null;
        Model.Pause();
        e.Handled = true;
        var source = Model.Player;
        try
        {
            await SourceDrag.StartAsync(pressed, asset, selection with { Streams = dragStreams ?? selection.Streams });
        }
        catch (Exception error) when (error is InvalidOperationException or IOException)
        {
            if (source == Model.Player)
            {
                Model.ReportFailure(asset, error.Message, error.StackTrace);
            }
        }
    }

    private void KeyPressed(object? sender, KeyEventArgs e)
    {
        if (!Model.HasSource || e.KeyModifiers != KeyModifiers.None ||
            e.Source is Visual element && element.GetSelfAndVisualAncestors().Any(v => v is TextBox or NumericUpDown or MenuItem))
        {
            return;
        }
        if (e.Key is not (Key.Space or Key.I or Key.O or Key.Left or Key.Right or Key.Home or Key.End))
        {
            return;
        }
        e.Handled = true;
        if (e.Key == Key.Space && !held.Add(e.Key))
        {
            return;
        }
        switch (e.Key)
        {
            case Key.Space:
                _ = Model.PlayAsync();
                break;
            case Key.Left or Key.Right:
                _ = Model.StepAsync(e.Key == Key.Left ? -1 : 1);
                break;
            case Key.I:
                Model.MarkIn();
                break;
            case Key.O:
                Model.MarkOut();
                break;
            case Key.Home or Key.End:
                Model.Seek(e.Key == Key.Home ? 0 : Model.Duration);
                break;
        }
    }

    private void ShowNames(object? sender, RoutedEventArgs e)
    {
        if (Model.HasSubclips)
        {
            BrowseRequested?.Invoke(Names);
            return;
        }
        var menu = new MenuFlyout();
        menu.Items.Add(WorkbenchMenu.Item(Model.StreamIcon, Model.Name, Model.ClearMarks, asset: true));
        menu.Items.Add(new Separator());
        menu.Items.Add(WorkbenchMenu.Item("Plus", UiLanguage.Get("SourceSaveRange"),
            () => SubclipRequested?.Invoke("SourceSaveRange"), Model.CanUseRange));
        menu.ShowAt(Names);
    }

    private void ShowManage(object? sender, RoutedEventArgs e)
    {
        var menu = new MenuFlyout();
        foreach (var (icon, key) in new[] { ("Edit", "SourceRename"), ("Copy", "SourceDuplicate"), ("Trash", "SourceRemove") })
        {
            menu.Items.Add(WorkbenchMenu.Item(icon, UiLanguage.Get(key), () => SubclipRequested?.Invoke(key)));
        }
        menu.ShowAt(Manage);
    }

    private void ShowZoom(object? sender, RoutedEventArgs e)
    {
        var menu = new MenuFlyout();
        menu.Items.Add(WorkbenchMenu.Item("Fit", UiLanguage.Get("SourceFit"), () => Model.Scale = 0));
        foreach (var scale in new[] { .25, .5, 1, 2, 4, 8 })
        {
            var label = scale == 1 ? "100% · " + UiLanguage.Get("SourceImageOne") : $"{scale * 100:0}%";
            menu.Items.Add(WorkbenchMenu.Item(scale == Model.Scale ? "Check" : "ZoomIn", label, () => Model.Scale = scale));
        }
        menu.ShowAt(ScaleButton);
    }

    private void Zoom(object? sender, PointerWheelEventArgs e)
    {
        if (bitmap is not null && Model.Player is { } source &&
            (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta)))
        {
            var scale = Model.Scale == 0 ? GridBackground.Width * (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1) /
                source.Width : Model.Scale;
            Model.Scale = Math.Clamp(scale * Math.Pow(1.2, e.Delta.Y), .025, 32);
            e.Handled = true;
        }
    }

    private void Play(object? sender, RoutedEventArgs e) => _ = Model.PlayAsync();
    private void PlayRange(object? sender, RoutedEventArgs e) => _ = Model.PlayAsync(true);
    private void Back(object? sender, RoutedEventArgs e) => _ = Model.StepAsync(-1);
    private void Forward(object? sender, RoutedEventArgs e) => _ = Model.StepAsync(1);
    private void MarkIn(object? sender, RoutedEventArgs e) => Model.MarkIn();
    private void MarkOut(object? sender, RoutedEventArgs e) => Model.MarkOut();
    private void Clear(object? sender, RoutedEventArgs e) => Model.ClearMarks();
    private void UseAll(object? sender, RoutedEventArgs e) => Model.Streams(SourceStreams.All);
    private void OnlyVideo(object? sender, RoutedEventArgs e) => Model.Streams(Model.VideoOnly ? SourceStreams.All : SourceStreams.VideoOnly);
    private void OnlyAudio(object? sender, RoutedEventArgs e) => Model.Streams(Model.AudioOnly ? SourceStreams.All : SourceStreams.AudioOnly);
    private void ToggleSpectrum(object? sender, RoutedEventArgs e) => Model.Spectrum = !Model.Spectrum;
    private void ToggleGrid(object? sender, RoutedEventArgs e) => Model.Checker = !Model.Checker;
    private void ZoomRange(object? sender, RoutedEventArgs e) => Model.ZoomRange();
    private void CreateSubclip(object? sender, RoutedEventArgs e) => SubclipRequested?.Invoke("SourceSaveRange");
    private void Place(object? sender, RoutedEventArgs e) => PlacementRequested?.Invoke(SourcePlacement.Place);
    private void Insert(object? sender, RoutedEventArgs e) => PlacementRequested?.Invoke(SourcePlacement.Insert);
    private void Overwrite(object? sender, RoutedEventArgs e) => PlacementRequested?.Invoke(SourcePlacement.Overwrite);
    private void ResumeRange(object? sender, RoutedEventArgs e) => Model.ResumeRange();

    public void Dispose()
    {
        Model.Dispose();
        Scope.Dispose();
    }
}
