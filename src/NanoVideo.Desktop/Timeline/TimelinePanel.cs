using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using static NanoVideo.Desktop.Workbench.WorkbenchIcon;

namespace NanoVideo.Desktop.Timeline;

internal sealed class TimelinePanel : UserControl
{
    private readonly PlaybackViewModel model;
    private readonly TimelineMinimap minimap;
    private readonly TimelineRuler ruler;
    private readonly TimelineBoard board;
    private readonly MarkerStrip markers;
    private readonly TimelineSummary summary = new();
    private readonly ScrollBar scroll;

    internal double ScrollOffset
    {
        get => scroll.Value;
        set => scroll.Value = Math.Clamp(value, 0, scroll.Maximum);
    }

    public TimelinePanel(PlaybackViewModel model)
    {
        this.model = model;
        DataContext = model;
        var editor = model.Editor;
        minimap = new(model) { Name = "TimelineMinimap", Margin = new(0, 2) };
        ruler = new(model) { Name = "TimelineRuler", Height = 23, ClipToBounds = true };
        var cursor = new TimelineCursor(model) { Name = "Playhead", IsHitTestVisible = false, ClipToBounds = true };
        markers = new(editor) { Name = "Markers", Height = 22, ClipToBounds = true };
        board = new(editor) { Name = "TimelineBoard", ClipToBounds = true };
        var fit = Button("Fit", "FitTimeline", model.Fit);
        var zoomIn = Button("ZoomIn", "ZoomTimeline", () => model.Zoom(2));
        var zoomOut = Button("ZoomOut", "ShrinkTimeline", () => model.Zoom(.5));
        fit.Name = "TimelineFit";
        zoomIn.Name = "TimelineZoomIn";
        summary.ReturnRequested += editor.ReturnToComposition;
        var gear = Button("Settings", "CurrentTimelineSettings", editor.Settings);
        gear.Name = "TimelineSettings";
        var ripple = Toggle(editor, "Ripple", "SequenceRipple", () => editor.Ripple, value => editor.Ripple = value);
        var overwrite = Toggle(editor, "Layers", "SequenceOverwrite", () => editor.Overwrite, value => editor.Overwrite = value);
        overwrite.Name = "TimelineOverwrite";
        var snap = Toggle(editor, "Magnet", "SequenceSnap", () => editor.Snap, value => editor.Snap = value);
        var controls = new StackPanel
        {
            Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Spacing = 1,
            Children = { summary, gear, ripple, snap, zoomOut, zoomIn, fit }
        };
        var toolbar = new TransportBar(model, false, controls);
        var add = Button("Add", "SequenceNewTrack", () => { });
        add.Name = "NewTrack";
        add.Flyout = TrackMenu(editor, null);
        var marker = Button("Marker", "SequenceAddMarker", () => { });
        marker.Name = "AddMarker";
        marker.Flyout = MarkerMenu(editor, () => editor.Now);
        var heading = TransportBar.Text("");
        var split = Button("Split", "SequenceSplit", () => editor.Split(editor.Now));
        split.Name = "TimelineSplit";
        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new(5, 0), Spacing = 3,
            VerticalAlignment = VerticalAlignment.Center, Children = { add, marker, split, overwrite, heading }
        };
        scroll = new ScrollBar
        {
            Orientation = Orientation.Vertical, Width = 12, SmallChange = TimelineTrackView.DEFAULT_HEIGHT
        };
        var area = new Grid
        {
            ColumnDefinitions = new($"{TimelineBoard.HEADER},*,Auto"), RowDefinitions = new("Auto,23,22,*"),
            Background = Brush.Parse("#242629"), ClipToBounds = true,
            Children = { header, minimap, ruler, markers, board, cursor, scroll }
        };
        Grid.SetRowSpan(header, 3);
        Grid.SetColumn(minimap, 1);
        Grid.SetRow(ruler, 1);
        Grid.SetColumn(ruler, 1);
        Grid.SetColumn(markers, 1);
        Grid.SetRow(markers, 2);
        Grid.SetRow(cursor, 1);
        Grid.SetColumn(cursor, 1);
        Grid.SetRowSpan(cursor, 3);
        Grid.SetRow(board, 3);
        Grid.SetColumnSpan(board, 2);
        Grid.SetRow(scroll, 3);
        Grid.SetColumn(scroll, 2);
        Grid.SetRow(area, 1);
        Content = new Grid { RowDefinitions = new("Auto,*"), Children = { toolbar, area } };

        void Layout()
        {
            var width = Bounds.Width;
            var nested = editor.Ancestors.Length > 0;
            summary.IsVisible = width >= (nested ? 285 : 850) && model.HasTimeline;
            summary.MaxWidth = Math.Clamp(width - 750, nested ? 30 : 0, 330);
            gear.IsVisible = width >= 353;
            snap.IsVisible = ripple.IsVisible = width >= 485;
            zoomOut.IsVisible = fit.IsVisible = width >= 230;
            var compact = Bounds.Height < 146;
            var minimal = Bounds.Height is > 0 and < 93;
            minimap.Height = compact ? 16 : 24;
            markers.IsVisible = (!compact || editor.Sequence.Markers.Length > 0) && !minimal;
            ruler.IsVisible = !minimal;
            header.IsVisible = !minimal;
            area.RowDefinitions[1].Height = new GridLength(minimal ? 0 : 23);
            area.RowDefinitions[2].Height = new GridLength(markers.IsVisible ? 22 : 0);
            heading.Text = $"{UiLanguage.Get("SequenceTrack")}   {editor.Sequence.Tracks.Length}";
            summary.ShowProject(editor.Document, editor.Ancestors);
            scroll.ViewportSize = board.Bounds.Height;
            scroll.LargeChange = Math.Max(TimelineTrackView.DEFAULT_HEIGHT, board.Bounds.Height);
            scroll.Maximum = Math.Max(0, board.ContentHeight - board.Bounds.Height);
            scroll.IsVisible = scroll.Maximum > 0;
            board.Offset = scroll.Value;
            Refresh();
        }

        void Refresh()
        {
            var view = model.Range;
            fit.IsEnabled = view.Start > 0 || view.Span != view.MaximumSpan;
            zoomOut.IsEnabled = view.Span < view.MaximumSpan;
            zoomIn.IsEnabled = view.Span > view.MinimumSpan;
            minimap.IsVisible = view.ContentDuration > 0 && Bounds.Width >= TimelineBoard.HEADER + 80 && Bounds.Height >= 118;
            minimap.Refresh();
            ruler.InvalidateVisual();
            markers.InvalidateVisual();
            board.InvalidateVisual();
            cursor.InvalidateVisual();
        }
        board.ScrollRequested += delta => scroll.Value = Math.Clamp(scroll.Value + delta, 0, scroll.Maximum);
        scroll.ValueChanged += (_, _) => board.Offset = scroll.Value;
        SizeChanged += (_, _) => Layout();
        board.SizeChanged += (_, _) => Layout();
        editor.LayoutChanged += Layout;
        editor.SelectionChanged += Refresh;
        var language = UiLanguage.Current;
        void LanguageChanged()
        {
            language = UiLanguage.Current;
            add.Flyout = TrackMenu(editor, null);
            marker.Flyout = MarkerMenu(editor, () => editor.Now);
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
                if (editor.HasChannels)
                {
                    board.InvalidateVisual();
                }
            }
        };
        area.AddHandler(PointerWheelChangedEvent, Navigate, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Layout();
    }

    public void Clear()
    {
        model.Editor.AudioView?.Clear();
        model.Editor.Pipeline = null;
        board.InvalidateVisual();
    }

    public void RefreshMedia() => board.InvalidateVisual();

    private static Button Toggle(TimelineEditorViewModel editor, string icon, string tipId, Func<bool> get, Action<bool> set)
    {
        var button = Button(icon, tipId, () => set(!get()));
        button.Name = "Timeline" + icon;
        void Update() => ((WorkbenchIcon)button.Content!).Foreground = Brush.Parse(get() ? "#73D8C1" : "#8D969D");
        editor.ModeChanged += Update;
        Update();
        return button;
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
            var anchor = overMap ? Math.Clamp(x * view.Extent, view.Start, view.At(1)) : view.At(x);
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
