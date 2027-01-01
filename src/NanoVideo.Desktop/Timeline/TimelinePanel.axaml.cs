using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using CommunityToolkit.Mvvm.Input;
using Track = NanoVideo.Core.Projects.Track;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TimelinePanel : UserControl
{
    private readonly PlaybackViewModel model;
    private readonly TimelineMinimap minimap;
    private readonly TimelineRuler ruler;
    private readonly TimelineBoard board;
    private readonly MarkerStrip markers;
    internal double ScrollOffset
    {
        get => TrackScroll.Value;
        set => TrackScroll.Value = Math.Clamp(value, 0, TrackScroll.Maximum);
    }

    public TimelinePanel(PlaybackViewModel model, WorkbenchStateStore? state = null)
    {
        InitializeComponent();
        this.model = model;
        DataContext = model;
        var editor = model.Editor;
        minimap = new(model) { Name = "TimelineMinimap", Margin = new(0, 2) };
        ruler = new(model) { Name = "TimelineRuler", Height = 23, ClipToBounds = true };
        var cursor = new TimelineCursor(model) { Name = "Playhead", IsHitTestVisible = false, ClipToBounds = true };
        markers = new(editor) { Name = "Markers", Height = 22, ClipToBounds = true };
        board = new(editor) { Name = "TimelineBoard", ClipToBounds = true };
        MinimapHost.Content = minimap;
        RulerHost.Content = ruler;
        MarkersHost.Content = markers;
        TracksHost.Content = board;
        CursorHost.Content = cursor;
        TrackScroll.SmallChange = TimelineTrackView.DEFAULT_HEIGHT;
        TrackDivider.RememberWidth(TrackArea, TimelineBoard.HEADER - 7, 193, 80 + TrackScroll.Width, state,
            store => store.TimelineHeaderWidth, (store, width) => store.TimelineHeaderWidth = width);
        Summary.ReturnRequested += editor.ReturnToComposition;
        Transport.Attach(model, false);
        Toggle(TimelineRipple, editor, () => editor.Ripple, value => editor.Ripple = value);
        Toggle(TimelineOverwrite, editor, () => editor.Overwrite, value => editor.Overwrite = value);
        Toggle(TimelineMagnet, editor, () => editor.Snap, value => editor.Snap = value);
        NewTrack.Flyout = TrackMenu(editor, null);
        AddMarker.Flyout = MarkerMenu(editor, () => editor.Now);

        void Layout()
        {
            var width = Bounds.Width;
            var nested = editor.Ancestors.Length > 0;
            Summary.IsVisible = width >= (nested ? 285 : 850) && model.HasTimeline;
            Summary.MaxWidth = Math.Clamp(width - 750, nested ? 30 : 0, 330);
            TimelineSettings.IsVisible = width >= 353;
            TimelineMagnet.IsVisible = TimelineRipple.IsVisible = width >= 485;
            TimelineZoomOut.IsVisible = TimelineFit.IsVisible = width >= 230;
            var compact = Bounds.Height < 146;
            var minimal = Bounds.Height is > 0 and < 93;
            minimap.Height = compact ? 16 : 24;
            markers.IsVisible = (!compact || editor.Sequence.Markers.Length > 0) && !minimal;
            ruler.IsVisible = !minimal;
            TrackHeader.IsVisible = !minimal;
            TrackArea.RowDefinitions[1].Height = new GridLength(minimal ? 0 : 23);
            TrackArea.RowDefinitions[2].Height = new GridLength(markers.IsVisible ? 22 : 0);
            TrackCount.Text = $"{UiLanguage.Get("SequenceTrack")}   {editor.Sequence.Tracks.Length}";
            Summary.ShowProject(editor.Document, editor.Ancestors);
            TrackScroll.ViewportSize = board.Bounds.Height;
            TrackScroll.LargeChange = Math.Max(TimelineTrackView.DEFAULT_HEIGHT, board.Bounds.Height);
            TrackScroll.Maximum = Math.Max(0, board.ContentHeight - board.Bounds.Height);
            TrackScroll.IsVisible = TrackScroll.Maximum > 0;
            board.Offset = TrackScroll.Value;
            Refresh();
        }

        void Refresh()
        {
            var view = model.Range;
            TimelineFit.IsEnabled = view.Start > 0 || view.Span != view.MaximumSpan;
            TimelineZoomOut.IsEnabled = view.Span < view.MaximumSpan;
            TimelineZoomIn.IsEnabled = view.Span > view.MinimumSpan;
            minimap.IsVisible = view.ContentDuration > 0 && Bounds.Width >= board.HeaderWidth + 80 && Bounds.Height >= 118;
            minimap.Refresh();
            ruler.InvalidateVisual();
            markers.InvalidateVisual();
            board.InvalidateVisual();
            cursor.InvalidateVisual();
        }
        board.ScrollRequested += delta => TrackScroll.Value = Math.Clamp(TrackScroll.Value + delta, 0, TrackScroll.Maximum);
        TrackScroll.ValueChanged += (_, _) => board.Offset = TrackScroll.Value;
        SizeChanged += (_, _) => Layout();
        board.SizeChanged += (_, _) => Layout();
        TrackDivider.PropertyChanged += (_, e) =>
        {
            if (e.Property == BoundsProperty)
            {
                // The track canvas spans both panes. Use the arranged edge, including DPI rounding.
                board.HeaderWidth = TrackDivider.Bounds.Right;
                Refresh();
            }
        };
        editor.LayoutChanged += Layout;
        editor.SelectionChanged += () =>
        {
            markers.InvalidateVisual();
            board.InvalidateVisual();
        };
        var language = UiLanguage.Current;
        void LanguageChanged()
        {
            language = UiLanguage.Current;
            NewTrack.Flyout = TrackMenu(editor, null);
            AddMarker.Flyout = MarkerMenu(editor, () => editor.Now);
            editor.Rebuild();
        }
        AttachedToVisualTree += (_, _) =>
        {
            UiLanguage.Changed += LanguageChanged;
            if (language != UiLanguage.Current)
            {
                LanguageChanged();
            }
        };
        DetachedFromVisualTree += (_, _) => UiLanguage.Changed -= LanguageChanged;
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(model.HasTimeline))
            {
                Layout();
            }
            else if (e.PropertyName == nameof(model.Range))
            {
                Refresh();
            }
            else if (e.PropertyName == nameof(model.Position))
            {
                minimap.RefreshPosition();
                cursor.InvalidateVisual();
                // Only channel headers depend on the clock. The playhead has its own drawing layer.
                if (board.HasVisibleChannels)
                {
                    board.InvalidateVisual();
                }
            }
        };
        ViewportPan.Attach(TrackArea, e =>
        {
            var tracks = e.Source == board;
            if (!tracks && e.Source != ruler && e.Source != markers)
            {
                return null;
            }
            var initial = model.Range;
            var top = ScrollOffset;
            var width = ruler.Bounds.Width;
            return delta =>
            {
                model.Range = initial.PanPixels(delta.X, width);
                if (tracks)
                {
                    ScrollOffset = top - delta.Y;
                }
            };
        });
        TrackArea.AddHandler(PointerWheelChangedEvent, Navigate, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Layout();
    }

    public void Clear()
    {
        model.Editor.AudioView?.Clear();
        model.Editor.Pipeline = null;
        board.InvalidateVisual();
    }

    public void RefreshMedia() => board.InvalidateVisual();

    internal void Ping(Track track, Clip? clip)
    {
        var editor = model.Editor;
        if (editor.FilterId is { } filter && editor.Rows.All(row => row.Track.Id != track.Id))
        {
            editor.Filter(filter);
        }
        foreach (var parent in editor.Sequence.Hierarchy(track).Skip(1).Where(item => editor.GroupClosed(item.Id)))
        {
            editor.ToggleExpanded(parent.Id);
        }
        if (clip is not null && (clip.End <= editor.Range.Start || clip.Start >= editor.Range.Start + editor.Range.Span))
        {
            model.Range = model.Range.MoveTo(clip.Start - editor.Origin - model.Range.Span / 4);
        }
        var id = clip?.Id ?? track.Id;
        board.Ping(id);
        Dispatcher.UIThread.Post(() =>
        {
            if (board.PingedId == id && editor.Rows.FirstOrDefault(row => row.IsTrack && row.Track.Id == track.Id) is { } row &&
                (row.Top < ScrollOffset || row.Top + row.Height > ScrollOffset + board.Bounds.Height))
            {
                ScrollOffset = row.Top - Math.Max(0, board.Bounds.Height - row.Height) / 2;
            }
        }, DispatcherPriority.Loaded);
    }

    private static void Toggle(Button button, TimelineEditorViewModel editor, Func<bool> get, Action<bool> set)
    {
        button.Command = new RelayCommand(() => set(!get()));
        void Update() => ((WorkbenchIcon)button.Content!).Foreground = get() ? TimelinePaint.Accent : TimelinePaint.Muted;
        WorkbenchTheme.Watch(button, Update);
        editor.ModeChanged += Update;
        Update();
    }

    internal static MenuFlyout TrackMenu(TimelineEditorViewModel editor, Guid? parent)
    {
        var menu = new MenuFlyout();
        foreach (var kind in Enum.GetValues<TrackKind>())
        {
            menu.Items.Add(NewTrackItem(editor, kind, parent));
        }
        if (parent is null)
        {
            menu.Items.Add(new Separator());
            void AddLayer(ClipKind kind, string label)
            {
                menu.Items.Add(WorkbenchMenu.Item(kind + "Layer", UiLanguage.Get(label), () =>
                {
                    var target = editor.Sequence.Tracks.FirstOrDefault(t =>
                        t.Id == editor.Selection.TrackId && t.Kind == TrackKind.Standard);
                    editor.InsertLayer(kind, target?.Id, editor.Now);
                }));
            }
            AddLayer(ClipKind.Text, "NewTextLayer");
            AddLayer(ClipKind.Adjustment, "LayerAdjustment");
            AddLayer(ClipKind.Empty, "LayerEmpty");
            AddLayer(ClipKind.Shape, "NewShapeLayer");
        }
        return menu;
    }

    internal static MenuItem NewTrackItem(TimelineEditorViewModel editor, TrackKind kind, Guid? parent, bool enabled = true) =>
        WorkbenchMenu.Item(kind == TrackKind.Group ? "FolderAdd" : "AddTrack", TimelineEditorViewModel.TrackName(kind),
            () => editor.AddTrack(kind, parent), enabled);

    internal static MenuFlyout MarkerMenu(TimelineEditorViewModel editor, Func<double> time)
    {
        var menu = new MenuFlyout();
        foreach (var kind in Enum.GetValues<MarkerKind>())
        {
            var icon = kind == MarkerKind.Point ? "Marker" : kind.ToString();
            menu.Items.Add(WorkbenchMenu.Item(icon, UiLanguage.Get("Marker" + kind), () => editor.AddMarker(kind, time())));
        }
        return menu;
    }

    private void Navigate(object? sender, PointerWheelEventArgs e)
    {
        var overMap = e.Source == minimap;
        var delta = e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X;
        if (e.KeyModifiers == KeyModifiers.Alt)
        {
            board.ResizeTrackAt(e.GetPosition(board), e.Delta.Y);
        }
        else if ((e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0)
        {
            var x = e.GetPosition(ruler).X / Math.Max(1, ruler.Bounds.Width);
            var view = model.Range;
            VideoTime anchor = overMap ? Math.Clamp(x * view.Extent, view.Start, view.At(1)) : view.At(x);
            model.Zoom(delta > 0 ? 1.4 : 1 / 1.4, anchor);
        }
        else if (overMap || e.KeyModifiers.HasFlag(KeyModifiers.Shift) || e.Delta.X != 0)
        {
            delta = e.Delta.X != 0 ? e.Delta.X : delta;
            model.Range = model.Range.Pan(-delta * model.Range.Span * .1);
        }
        else
        {
            board.Scroll(-delta * TimelineTrackView.DEFAULT_HEIGHT);
        }
        e.Handled = true;
    }
}
