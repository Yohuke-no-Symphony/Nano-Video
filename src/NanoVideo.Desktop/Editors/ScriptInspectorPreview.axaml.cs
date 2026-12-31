using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Editors;

internal sealed partial class ScriptInspectorPreview : UserControl
{
    private double position;
    private double zoom = 1;
    private Vector offset;

    internal ScriptInspectorPreview(Guid id, Func<double, ScriptPreviewSession> create,
        Func<double, ScriptPreviewSession?>? retry = null, string? fallbackStatus = null)
    {
        InitializeComponent();
        Name = "ScriptInspectorPreview";
        Tag = id;
        DataContext = null;
        Surface.SizeChanged += (_, _) => UpdateView();
        ViewportPan.Attach(Surface, _ =>
        {
            Surface.Cancel();
            var initial = offset;
            return delta =>
            {
                offset = initial + delta;
                UpdateView();
            };
        });
        Surface.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Home && e.KeyModifiers == KeyModifiers.None)
            {
                ResetView();
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        ZoomOut.Click += (_, _) => Scale(1 / 1.25);
        ZoomIn.Click += (_, _) => Scale(1.25);
        Fit.Click += (_, _) => ResetView();
        _ = new InspectorVisibility(this, visible =>
        {
            if (!visible)
            {
                if (Session is { } previous)
                {
                    position = previous.Position;
                    previous.Dispose();
                    DataContext = null;
                }
                Surface.Dispose();
                Status.IsVisible = false;
                FallbackStatus.IsVisible = false;
                Controls.IsVisible = true;
                Surface.IsVisible = true;
            }
            else if (Session is null)
            {
                Start(create(position), fallbackStatus);
            }
        });

        void Start(ScriptPreviewSession session, string? warning)
        {
            var first = true;
            session.Presented += (frame, reader) =>
            {
                if (Session != session)
                {
                    return;
                }
                Surface.Present(new("Canvas", "preview", Drawing: frame.Drawing), reader, stretch: true);
                if (first)
                {
                    first = false;
                    if (warning is null)
                    {
                        Accepted?.Invoke();
                    }
                    else
                    {
                        FallbackStatus.Text = warning;
                        FallbackStatus.IsVisible = true;
                    }
                }
            };
            session.Failed += error =>
            {
                if (Session != session)
                {
                    return;
                }
                Surface.Dispose();
                Failed?.Invoke(error);
                if (first && warning is null && Session == session && retry?.Invoke(session.Position) is { } previous)
                {
                    Start(previous, UiLanguage.Format("PreviewFailedFallback", error.Message));
                    return;
                }
                Surface.IsVisible = false;
                Controls.IsVisible = false;
                FallbackStatus.IsVisible = false;
                Status.Text = error.Message;
                Status.IsVisible = true;
            };
            DataContext = session;
            Surface.Input = session.Input;
            UpdateView();
        }
    }

    internal ScriptPreviewSession? Session => DataContext as ScriptPreviewSession;
    internal event Action? Accepted;
    internal event Action<Exception>? Failed;

    private void Scale(double factor)
    {
        var next = Math.Clamp(zoom * factor, .1, 32);
        offset *= next / zoom;
        zoom = next;
        UpdateView();
        Surface.Focus();
    }

    private void ResetView()
    {
        zoom = 1;
        offset = default;
        UpdateView();
        Surface.Focus();
    }

    private void UpdateView()
    {
        var size = Surface.Bounds.Size;
        var x = offset.X + (1 - zoom) * size.Width / 2;
        var y = offset.Y + (1 - zoom) * size.Height / 2;
        Surface.PreviewTransform = Matrix.CreateScale(zoom, zoom) * Matrix.CreateTranslation(x, y);
        Surface.InvalidateVisual();
        Session?.SetViewport(size.Width, size.Height, zoom);
    }
}
