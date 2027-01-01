using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Workbench;
using CommunityToolkit.Mvvm.Input;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class PreviewPanel : UserControl
{
    internal PreviewHeader Header { get; }

    private readonly PlaybackViewModel model;
    private readonly SkiaFrameView view;
    private readonly PreviewHandles handles;
    private double zoom;
    private Vector translation;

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
        Header = new(model, this);
        ToolHeaderActions.Attach(this, Header, InlineHeader);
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
            RefreshIndicator();
            RefreshMute();
        }

        void RefreshIndicator()
        {
            PreviewFidelity.IsVisible = model.ShowingSimplified || model.RebuildingFrame;
            Indicator.Text = UiLanguage.Get(model.RebuildingFrame ? "PreviewRebuilding" : "SimplifiedPreview");
        }

        void RefreshMute()
        {
            var label = UiLanguage.Get(model.Audio.IsMuted ? "PreviewUnmute" : "PreviewMute");
            ToolTip.SetTip(PreviewMute, label);
            AutomationProperties.SetName(PreviewMute, label);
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
            if (e.PropertyName == nameof(model.TransparencyGrid))
            {
                view.TransparencyGrid = model.TransparencyGrid;
            }
            if (e.PropertyName == nameof(model.Dimensions))
            {
                Reset();
            }
            if (e.PropertyName is nameof(model.ShowingSimplified) or nameof(model.RebuildingFrame))
            {
                RefreshIndicator();
            }
        };
        model.Audio.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(model.Audio.IsMuted))
            {
                RefreshMute();
            }
        };
        PreviewViewport.SizeChanged += (_, _) =>
        {
            var width = PreviewViewport.Bounds.Width;
            PreviewVolume.Width = Math.Clamp(width - 280, 54, 92);
            PreviewZoomOut.IsVisible = PreviewZoomIn.IsVisible = width >= 395;
            PreviewScale.IsVisible = width >= 460;
            Apply();
        };
        PreviewViewport.PointerWheelChanged += (_, e) =>
        {
            Zoom(e.Delta.Y > 0 ? 1.25 : .8, e.GetPosition(PreviewViewport));
            e.Handled = true;
        };
        ViewportPan.Attach(PreviewViewport, _ =>
        {
            if (CanvasEditor.IsVisible || zoom <= FitScale)
            {
                return null;
            }
            var original = translation;
            return delta =>
            {
                translation = original + delta;
                Apply();
            };
        });
        PreviewViewport.PointerPressed += (_, e) =>
        {
            if (!CanvasEditor.IsVisible && e.ClickCount == 2 && e.GetCurrentPoint(PreviewViewport).Properties.IsLeftButtonPressed)
            {
                Reset();
                e.Handled = true;
            }
        };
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
    }

    private void RefreshScale()
    {
        PreviewScale.Text = zoom > 0 ? $"{zoom * 100:0}%" : UiLanguage.Get("SequenceFit");
        ToolTip.SetTip(PreviewScale, UiLanguage.Format("SequencePreviewTip", FitScale * 100));
    }
}
