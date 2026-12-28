using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using VisualMusic.Desktop.Rendering;
using VisualMusic.Desktop.Workbench;
using static VisualMusic.Desktop.Workbench.WorkbenchIcon;

namespace VisualMusic.Desktop.Timeline;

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
        var hint = TransportBar.Text(model.EmptyPreview);
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        hint.MaxWidth = 440;
        hint.Margin = new(10, 0);
        viewport = new()
        {
            Name = "PreviewViewport", Background = Brush.Parse("#111315"), ClipToBounds = true,
            Children = { view, hint, handles }
        };
        scale.Width = 46;
        scale.TextAlignment = TextAlignment.Center;
        scale.Name = "PreviewScale";
        var minus = Button("Minus", "缩小画面", () => Zoom(.8));
        var plus = Button("Plus", "放大画面", () => Zoom(1.25));
        plus.Name = "PreviewZoomIn";
        var fit = Button("Fit", "适应窗口（双击画面）", Reset);
        fit.Name = "PreviewFit";
        var tools = new StackPanel
        {
            Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Spacing = 1,
            Children = { minus, scale, plus, fit }
        };
        var bar = new TransportBar(model, true, tools);
        Grid.SetRow(bar, 1);
        Content = new Grid { RowDefinitions = new("*,Auto"), Children = { viewport, bar }, ClipToBounds = true };
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(model.EmptyPreview))
            {
                hint.Text = model.EmptyPreview;
                ToolTip.SetTip(hint, hint.Text?.Length > 0 ? hint.Text : null);
            }
            if (e.PropertyName == nameof(model.Dimensions))
            {
                Reset();
            }
        };
        viewport.SizeChanged += (_, _) => Apply();
        viewport.PointerWheelChanged += (_, e) =>
        {
            Zoom(e.Delta.Y > 0 ? 1.25 : .8, e.GetPosition(viewport));
            e.Handled = true;
        };
        viewport.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(viewport).Properties.IsLeftButtonPressed)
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
        scale.Text = zoom > 0 ? $"{zoom * 100:0}%" : UiLanguage.Get("SequenceFit");
        ToolTip.SetTip(scale, UiLanguage.Format("SequencePreviewTip", FitScale * 100));
        viewport.Cursor = zoom > FitScale ? new(StandardCursorType.SizeAll) : Cursor.Default;
    }
}
