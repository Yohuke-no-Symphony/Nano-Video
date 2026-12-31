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
using CommunityToolkit.Mvvm.Input;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class PreviewPanel : UserControl
{
    private readonly PlaybackViewModel model;
    private readonly SkiaFrameView view;
    private readonly PreviewHandles handles;
    private double zoom;
    private Vector translation;
    private Point? dragStart;
    private Vector original;

    public PreviewPanel(PlaybackViewModel model, SkiaFrameView view)
    {
        InitializeComponent();
        this.model = model;
        this.view = view;
        DataContext = model;
        handles = new(model) { Name = "PreviewHandles" };
        PreviewViewport.Children.Insert(0, view);
        PreviewViewport.Children.Insert(1, handles);
        handles.EditText += clip =>
        {
            if (clip.Text is { } text)
            {
                CanvasEditor.MaxWidth = Math.Max(160, Bounds.Width * .85);
                CanvasEditor.Begin(new(clip.Id, text.Content));
            }
        };
        CanvasEditor.Committed += draft =>
        {
            if (model.Editor.Sequence.Tracks.Any(track => track.Clips.Any(c => c.Id == draft.Id)))
            {
                model.Editor.ChangeText(draft.Id, draft.Content);
            }
        };
        PreviewZoomOut.Command = new RelayCommand(() => Zoom(.8));
        PreviewZoomIn.Command = new RelayCommand(() => Zoom(1.25));
        PreviewFit.Command = new RelayCommand(Reset);
        QualityButton.Name = "PreviewQuality";
        var qualities = Selector(QualityButton,
            new[] { PreviewQuality.Full, PreviewQuality.Half, PreviewQuality.Quarter, PreviewQuality.Auto }, model.SelectQuality);
        var rates = Selector(PreviewFrameRate, PreviewFrameRates.Choices, model.SelectPreviewFrameRate);
        view.TransparencyGrid = model.TransparencyGrid;
        Transport.Attach(model, true);
        RefreshHint();
        void RefreshHint()
        {
            Hint.Text = model.EmptyPreview;
            Hint.IsVisible = Hint.Text.Length > 0;
            // Localized status labels must let clicks reach the preview handles beneath them.
            Hint.IsHitTestVisible = model.HasPreviewDetails;
            ToolTip.SetTip(Hint, model.HasPreviewDetails ? Hint.Text : null);
            Progress.DataContext = model.PreviewTask;
            Progress.IsVisible = model.PreviewTask is not null;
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
            var width = PreviewViewport.Bounds.Width;
            PreviewFrameRate.Content = width < 280 ? $"{previewLabel} ▾"
                : width >= 475 && effective < timeline ? $"{previewLabel} / {timelineLabel} fps ▾" : $"{previewLabel} fps ▾";
            var description = UiLanguage.Format("PreviewFrameRateTip", previewLabel, timelineLabel);
            ToolTip.SetTip(PreviewFrameRate, description);
            Avalonia.Automation.AutomationProperties.SetHelpText(PreviewFrameRate, description);
        }
        void RefreshQuality()
        {
            PreviewFidelity.IsVisible = model.ShowingSimplified || model.RebuildingFrame;
            Indicator.Text = UiLanguage.Get(model.RebuildingFrame ? "PreviewRebuilding" : "SimplifiedPreview");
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
            QualityButton.Content = $"{detail} ▾";
            ToolTip.SetTip(QualityButton, $"{UiLanguage.Get("PreviewQuality")} · {actual}    {SizeLabel(model.PreviewDivisor)}");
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
        PreviewViewport.SizeChanged += (_, _) =>
        {
            var width = PreviewViewport.Bounds.Width;
            AddTextLayer.IsVisible = AddShapeLayer.IsVisible = width >= 475;
            PreviewZoomOut.IsVisible = PreviewZoomIn.IsVisible = width >= 385;
            PreviewScale.IsVisible = width >= 555;
            PreviewTransparencyGrid.IsVisible = width >= 215;
            SimplifiedPreview.IsVisible = width >= 245;
            RefreshFrameRate();
            Apply();
        };
        PreviewViewport.PointerWheelChanged += (_, e) =>
        {
            Zoom(e.Delta.Y > 0 ? 1.25 : .8, e.GetPosition(PreviewViewport));
            e.Handled = true;
        };
        PreviewViewport.PointerPressed += (_, e) =>
        {
            if (CanvasEditor.IsVisible || !e.GetCurrentPoint(PreviewViewport).Properties.IsLeftButtonPressed)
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
                dragStart = e.GetPosition(PreviewViewport);
                original = translation;
                e.Pointer.Capture(PreviewViewport);
                e.Handled = true;
            }
        };
        PreviewViewport.PointerMoved += (_, e) =>
        {
            if (dragStart is { } start)
            {
                translation = original + (e.GetPosition(PreviewViewport) - start);
                Apply();
            }
        };
        PreviewViewport.PointerReleased += (_, e) =>
        {
            if (e.Pointer.Captured == PreviewViewport)
            {
                e.Pointer.Capture(null);
            }
        };
        PreviewViewport.PointerCaptureLost += (_, _) => dragStart = null;
    }

    private static MenuFlyout Selector<T>(Button button, IEnumerable<T> values, Action<T> select)
    {
        var menu = new MenuFlyout();
        button.Flyout = menu;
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
        return menu;
    }

    private double FitScale => Math.Min(PreviewViewport.Bounds.Width, PreviewViewport.Bounds.Height * model.AspectRatio) / model.CanvasWidth;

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
        var center = new Rect(PreviewViewport.Bounds.Size).Center;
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
        var x = Math.Max(0, (width - PreviewViewport.Bounds.Width) / 2);
        var y = Math.Max(0, (width / model.AspectRatio - PreviewViewport.Bounds.Height) / 2);
        translation = new(Math.Clamp(translation.X, -x, x), Math.Clamp(translation.Y, -y, y));
        var ratio = zoom > 0 ? zoom / FitScale : 1;
        view.RenderTransformOrigin = RelativePoint.Center;
        var transform = Matrix.CreateScale(ratio, ratio) * Matrix.CreateTranslation(translation);
        view.RenderTransform = new MatrixTransform(transform);
        handles.UpdateView(transform);
        RefreshScale();
        PreviewViewport.Cursor = zoom > FitScale ? new(StandardCursorType.SizeAll) : Cursor.Default;
    }

    private void RefreshScale()
    {
        PreviewScale.Text = zoom > 0 ? $"{zoom * 100:0}%" : UiLanguage.Get("SequenceFit");
        ToolTip.SetTip(PreviewScale, UiLanguage.Format("SequencePreviewTip", FitScale * 100));
    }
}
