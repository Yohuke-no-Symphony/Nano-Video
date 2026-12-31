using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Tasks;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;
using static NanoVideo.Desktop.Workbench.WorkbenchIcon;

namespace NanoVideo.Desktop.Timeline;

internal sealed class PreviewPanel : UserControl
{
    private readonly PlaybackViewModel model;
    private readonly SkiaFrameView view;
    private readonly Grid viewport;
    private readonly PreviewHandles handles;
    private readonly TextBlock scale = TransportBar.Text(UiLanguage.Get("SequenceFit"));
    private double zoom;
    private Vector translation;
    private Point? dragStart;
    private Vector original;

    public PreviewPanel(PlaybackViewModel model, SkiaFrameView view)
    {
        this.model = model;
        this.view = view;
        DataContext = model;
        handles = new(model) { Name = "PreviewHandles" };
        var editor = new CanvasTextEditor();
        handles.EditText += clip =>
        {
            if (clip.Text is { } text)
            {
                editor.MaxWidth = Math.Max(160, Bounds.Width * .85);
                editor.Begin(new(clip.Id, text.Content));
            }
        };
        editor.Committed += draft =>
        {
            if (model.Editor.Sequence.Tracks.Any(track => track.Clips.Any(c => c.Id == draft.Id)))
            {
                model.Editor.ChangeText(draft.Id, draft.Content);
            }
        };
        var hint = TransportBar.Text("");
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        hint.MaxWidth = 440;
        hint.Margin = new(10, 0);
        var progress = new TaskProgressView { MaxWidth = 280, Margin = new(16, 0), IsHitTestVisible = false };
        var retry = new Button
        {
            Name = "RetryPreview", Content = Caption("Refresh", "Tasks.RetryPreview"),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        retry.Click += (_, _) => model.RetryPreview();
        var overlay = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center, Spacing = 10,
            Children = { hint, progress, retry }
        };
        viewport = new()
        {
            Name = "PreviewViewport", Background = Brush.Parse("#111315"), ClipToBounds = true,
            Children = { view, handles, overlay, editor }
        };
        scale.Width = 46;
        scale.TextAlignment = TextAlignment.Center;
        scale.Name = "PreviewScale";
        var minus = Button("Minus", "ShrinkPreview", () => Zoom(.8));
        var plus = Button("Plus", "ZoomPreview", () => Zoom(1.25));
        plus.Name = "PreviewZoomIn";
        var fit = Button("Fit", "FitPreview", Reset);
        fit.Name = "PreviewFit";
        var text = Button("TextLayer", "NewTextLayer", () => model.Editor.InsertLayer(ClipKind.Text));
        var shape = Button("ShapeLayer", "NewShapeLayer", () => model.Editor.InsertLayer(ClipKind.Shape));
        text.Name = "AddTextLayer";
        shape.Name = "AddShapeLayer";
        var qualities = new MenuFlyout();
        var quality = Selector("PreviewQuality", qualities,
            new[] { PreviewQuality.Full, PreviewQuality.Half, PreviewQuality.Quarter, PreviewQuality.Auto }, model.SelectQuality);
        var rates = new MenuFlyout();
        var frameRate = Selector("PreviewFrameRate", rates, PreviewFrameRates.Choices, model.SelectPreviewFrameRate);
        var grid = new ToggleButton
        {
            Name = "PreviewTransparencyGrid", IsChecked = model.TransparencyGrid, Classes = { "tool" },
            Height = 28, Width = 28, MinWidth = 0, Padding = new(5), VerticalAlignment = VerticalAlignment.Center,
            Content = new WorkbenchIcon { Kind = "SourceGrid", Width = 16, Height = 16 }
        };
        UiLanguage.Bind(grid, Avalonia.Automation.AutomationProperties.NameProperty, "SourceAlpha");
        UiLanguage.Bind(grid, ToolTip.TipProperty, "SourceAlpha");
        grid.IsCheckedChanged += (_, _) => model.TransparencyGrid = grid.IsChecked == true;
        view.TransparencyGrid = model.TransparencyGrid;
        var simplify = new ToggleButton
        {
            Name = "SimplifiedPreview", IsChecked = model.SimplifiedPreview, Classes = { "tool" },
            Height = 28, Width = 28, MinWidth = 0, Padding = new(5), VerticalAlignment = VerticalAlignment.Center,
            Content = new WorkbenchIcon { Kind = "SimplifiedPreview", Width = 16, Height = 16 }
        };
        UiLanguage.Bind(simplify, Avalonia.Automation.AutomationProperties.NameProperty, "SimplifiedPreview");
        UiLanguage.Bind(simplify, ToolTip.TipProperty, "SimplifiedPreviewTip");
        simplify.IsCheckedChanged += (_, _) => model.SimplifiedPreview = simplify.IsChecked == true;
        var indicator = new TextBlock { Foreground = Brushes.White, FontSize = 11 };
        var badge = new Border
        {
            Name = "PreviewFidelity", IsHitTestVisible = false, IsVisible = false,
            CornerRadius = new(4), HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top, Background = Brush.Parse("#D029323F"),
            Padding = new(7, 3), Margin = new(8), Child = indicator
        };
        viewport.Children.Add(badge);
        var tools = new StackPanel
        {
            Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Spacing = 1,
            Children = { frameRate, text, shape, quality, simplify, grid, minus, scale, plus, fit }
        };
        var bar = new TransportBar(model, true, tools);
        Grid.SetRow(bar, 1);
        // Set the task context before attachment so an idle view cannot inherit the player's DataContext.
        RefreshHint();
        Content = new Grid { RowDefinitions = new("*,Auto"), Children = { viewport, bar }, ClipToBounds = true };
        void RefreshHint()
        {
            hint.Text = model.EmptyPreview;
            hint.IsVisible = hint.Text.Length > 0;
            // Localized status labels must let clicks reach the preview handles beneath them.
            hint.IsHitTestVisible = model.HasPreviewDetails;
            ToolTip.SetTip(hint, model.HasPreviewDetails ? hint.Text : null);
            progress.DataContext = model.PreviewTask;
            progress.IsVisible = model.PreviewTask is not null;
            retry.IsVisible = model.CanRetryPreview;
        }
        void RefreshLabels()
        {
            RefreshHint();
            RefreshScale();
            RefreshQuality();
            RefreshFrameRate();
        }
        void RefreshFrameRate()
        {
            var timeline = (double)model.Rate.Numerator / model.Rate.Denominator;
            var selected = model.PreviewFrameRate;
            var effective = selected == 0 ? timeline : Math.Min(timeline, selected);
            var timelineLabel = timeline.ToString("0.###");
            var previewLabel = effective.ToString("0.###");
            foreach (var item in rates.Items.OfType<MenuItem>())
            {
                var value = (int)item.Tag!;
                item.Header = value == 0 ? UiLanguage.Format("PreviewFrameRateFollow", timelineLabel)
                    : value > timeline ? UiLanguage.Format("PreviewFrameRateCapped", value, timelineLabel)
                    : $"{value} fps";
                ((WorkbenchIcon)item.Icon!).Opacity = value == selected ? 1 : 0;
            }
            var width = viewport.Bounds.Width;
            frameRate.Content = width < 280 ? $"{previewLabel} ▾"
                : width >= 475 && effective < timeline ? $"{previewLabel} / {timelineLabel} fps ▾" : $"{previewLabel} fps ▾";
            var description = UiLanguage.Format("PreviewFrameRateTip", previewLabel, timelineLabel);
            ToolTip.SetTip(frameRate, description);
            Avalonia.Automation.AutomationProperties.SetHelpText(frameRate, description);
        }
        void RefreshQuality()
        {
            simplify.IsChecked = model.SimplifiedPreview;
            badge.IsVisible = model.ShowingSimplified || model.RebuildingFrame;
            indicator.Text = UiLanguage.Get(model.RebuildingFrame ? "PreviewRebuilding" : "SimplifiedPreview");
            string SizeLabel(int divisor)
            {
                var size = new PreviewRender(divisor).RasterSize(new(model.CanvasWidth, model.CanvasHeight));
                return $"{size.Width} × {size.Height}";
            }
            foreach (var item in qualities.Items.OfType<MenuItem>())
            {
                var level = (PreviewQuality)item.Tag!;
                var label = UiLanguage.Get($"Preview{level}");
                var divisor = level switch
                {
                    PreviewQuality.Half => 2,
                    PreviewQuality.Quarter => 4,
                    _ => 1
                };
                item.Header = level == PreviewQuality.Auto ? label : $"{label}    {SizeLabel(divisor)}";
                ((WorkbenchIcon)item.Icon!).Opacity = level == model.Quality ? 1 : 0;
            }
            var selected = UiLanguage.Get($"Preview{model.Quality}");
            var actual = UiLanguage.Get(model.PreviewDivisor switch
            {
                2 => "PreviewHalf", 4 => "PreviewQuarter", _ => "PreviewFull"
            });
            var detail = model.Quality == PreviewQuality.Auto && model.PreviewDivisor > 1
                ? $"{selected} · {actual}" : selected;
            quality.Content = $"{detail} ▾";
            ToolTip.SetTip(quality, $"{UiLanguage.Get("PreviewQuality")} · {actual}    {SizeLabel(model.PreviewDivisor)}");
        }
        AttachedToVisualTree += (_, _) =>
        {
            UiLanguage.Changed += RefreshLabels;
            RefreshLabels();
        };
        DetachedFromVisualTree += (_, _) => UiLanguage.Changed -= RefreshLabels;
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(model.EmptyPreview) or nameof(model.PreviewTask) or nameof(model.CanRetryPreview))
            {
                RefreshHint();
            }
            if (e.PropertyName is nameof(model.PreviewFrameRate) or nameof(model.Rate))
            {
                RefreshFrameRate();
            }
            if (e.PropertyName == nameof(model.TransparencyGrid))
            {
                grid.IsChecked = model.TransparencyGrid;
                view.TransparencyGrid = model.TransparencyGrid;
            }
            if (e.PropertyName == nameof(model.Dimensions))
            {
                Reset();
                RefreshQuality();
            }
            if (e.PropertyName is nameof(model.Quality) or nameof(model.PreviewDivisor) or nameof(model.SimplifiedPreview)
                or nameof(model.ShowingSimplified) or nameof(model.RebuildingFrame))
            {
                RefreshQuality();
            }
        };
        viewport.SizeChanged += (_, _) =>
        {
            var width = viewport.Bounds.Width;
            text.IsVisible = shape.IsVisible = width >= 475;
            minus.IsVisible = plus.IsVisible = width >= 385;
            scale.IsVisible = width >= 555;
            grid.IsVisible = width >= 215;
            simplify.IsVisible = width >= 245;
            RefreshFrameRate();
            Apply();
        };
        viewport.PointerWheelChanged += (_, e) =>
        {
            Zoom(e.Delta.Y > 0 ? 1.25 : .8, e.GetPosition(viewport));
            e.Handled = true;
        };
        viewport.PointerPressed += (_, e) =>
        {
            if (editor.IsVisible || !e.GetCurrentPoint(viewport).Properties.IsLeftButtonPressed)
            {
                return;
            }
            if (e.ClickCount == 2)
            {
                Reset();
                e.Handled = true;
            }
            else if (zoom > FitScale)
            {
                dragStart = e.GetPosition(viewport);
                original = translation;
                e.Pointer.Capture(viewport);
                e.Handled = true;
            }
        };
        viewport.PointerMoved += (_, e) =>
        {
            if (dragStart is { } start)
            {
                translation = original + (e.GetPosition(viewport) - start);
                Apply();
            }
        };
        viewport.PointerReleased += (_, e) =>
        {
            if (e.Pointer.Captured == viewport)
            {
                e.Pointer.Capture(null);
            }
        };
        viewport.PointerCaptureLost += (_, _) => dragStart = null;
    }

    private static Button Selector<T>(string name, MenuFlyout menu, IEnumerable<T> values, Action<T> select)
    {
        var button = new Button
        {
            Name = name, Classes = { "flat" }, Height = 28, MinWidth = 0, FontSize = 12, Flyout = menu,
            Padding = new(5, 0), HorizontalContentAlignment = HorizontalAlignment.Center
        };
        UiLanguage.Bind(button, Avalonia.Automation.AutomationProperties.NameProperty, name);
        // Populate before MenuFlyout creates its first presenter, including keyboard activation.
        foreach (var value in values)
        {
            var item = WorkbenchMenu.Item("Check", "", () => select(value));
            item.Tag = value;
            item.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None)
                {
                    select(value);
                    menu.Hide();
                    e.Handled = true;
                }
            };
            menu.Items.Add(item);
        }
        return button;
    }

    private double FitScale => Math.Min(viewport.Bounds.Width, viewport.Bounds.Height * model.AspectRatio) / model.CanvasWidth;

    public void Reset()
    {
        zoom = 0;
        translation = default;
        Apply();
    }

    private void Zoom(double factor, Point? focus = null)
    {
        var previous = zoom > 0 ? zoom : FitScale;
        if (previous <= 0)
        {
            return;
        }
        zoom = Math.Clamp(previous * factor, Math.Min(FitScale, .05), Math.Max(FitScale, 4));
        var center = new Rect(viewport.Bounds.Size).Center;
        var pivot = (focus ?? center) - center;
        translation = pivot - (pivot - translation) * (zoom / previous);
        Apply();
    }

    private void Apply()
    {
        if (FitScale <= 0)
        {
            return;
        }
        var width = model.CanvasWidth * zoom;
        var x = Math.Max(0, (width - viewport.Bounds.Width) / 2);
        var y = Math.Max(0, (width / model.AspectRatio - viewport.Bounds.Height) / 2);
        translation = new(Math.Clamp(translation.X, -x, x), Math.Clamp(translation.Y, -y, y));
        var ratio = zoom > 0 ? zoom / FitScale : 1;
        view.RenderTransformOrigin = RelativePoint.Center;
        var transform = Matrix.CreateScale(ratio, ratio) * Matrix.CreateTranslation(translation);
        view.RenderTransform = new MatrixTransform(transform);
        handles.UpdateView(transform);
        RefreshScale();
        viewport.Cursor = zoom > FitScale ? new(StandardCursorType.SizeAll) : Cursor.Default;
    }

    private void RefreshScale()
    {
        scale.Text = zoom > 0 ? $"{zoom * 100:0}%" : UiLanguage.Get("SequenceFit");
        ToolTip.SetTip(scale, UiLanguage.Format("SequencePreviewTip", FitScale * 100));
    }
}
