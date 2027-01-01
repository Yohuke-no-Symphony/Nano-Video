using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace NanoVideo.Desktop.Workbench;

internal sealed class WorkbenchStateStore
{
    private readonly string path;
    private WorkbenchState state = new();
    private IDisposable? pending;

    internal WorkbenchStateStore(string directory)
    {
        path = Path.Combine(directory, "window-state.json");
        try
        {
            if (WorkbenchLayoutStore.Read<WorkbenchState>(path) is { } saved)
            {
                state = saved;
            }
            // Migrate the two project browser values before the first preferences write drops them.
            else if (WorkbenchLayoutStore.Read<WorkbenchState>(Path.Combine(directory, "settings.json")) is { } previous &&
                (previous.ProjectTwoColumns || previous.ProjectThumbnailSize > 0))
            {
                state = previous;
                Save();
            }
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning(error.Message);
        }
    }

    internal event Action? WidthsChanged;
    internal event Action? AssetViewChanged;

    internal double? AssetTreeWidth
    {
        get => state.AssetTreeWidth;
        set => Update(state with { AssetTreeWidth = value }, WidthsChanged);
    }

    internal double? TimelineHeaderWidth
    {
        get => state.TimelineHeaderWidth;
        set => Update(state with { TimelineHeaderWidth = value }, WidthsChanged);
    }

    internal double PreviewVolume
    {
        get => Math.Clamp(state.PreviewVolume, 0, 1);
        set => Update(state with { PreviewVolume = value });
    }

    internal bool ProjectTwoColumns => state.ProjectTwoColumns;
    internal double ProjectThumbnailSize => state.ProjectThumbnailSize;

    internal void SetAssetView(bool twoColumns, double size) =>
        Update(state with { ProjectTwoColumns = twoColumns, ProjectThumbnailSize = size }, AssetViewChanged);

    internal void Track(Window window, bool welcome = false)
    {
        var placement = welcome ? state.WelcomeWindow : state.MainWindow;
        if (placement is { IsValid: true })
        {
            var screens = window.Screens.All.Select(screen => (screen.WorkingArea, screen.Scaling));
            placement = placement.Fit(screens, new(window.MinWidth, window.MinHeight));
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Position = new((int)Math.Round(placement.X), (int)Math.Round(placement.Y));
            window.Width = placement.Width;
            window.Height = placement.Height;
            if (placement.Maximized)
            {
                window.WindowState = WindowState.Maximized;
            }
        }

        void Capture()
        {
            if (!window.IsVisible)
            {
                return;
            }
            if (window.WindowState == WindowState.Normal)
            {
                var point = window.Position;
                var size = window.ClientSize;
                placement = new(point.X, point.Y, size.Width, size.Height, window.RenderScaling);
            }
            else if (window.WindowState == WindowState.Maximized && placement is not null)
            {
                placement = placement with { Maximized = true };
            }
            else
            {
                return;
            }
            if (placement.IsValid)
            {
                Update(welcome ? state with { WelcomeWindow = placement } : state with { MainWindow = placement });
            }
        }

        window.Opened += (_, _) =>
        {
            Capture();
            window.PositionChanged += (_, _) => Capture();
            window.Resized += (_, _) => Capture();
            window.PropertyChanged += (_, change) =>
            {
                if (change.Property == Window.WindowStateProperty)
                {
                    Capture();
                }
            };
        };
        window.Closed += (_, _) =>
        {
            if (pending is not null)
            {
                Save();
            }
        };
    }

    private void Update(WorkbenchState next, Action? notify = null)
    {
        if (next == state)
        {
            return;
        }
        state = next;
        pending?.Dispose();
        pending = DispatcherTimer.RunOnce(Save, TimeSpan.FromMilliseconds(400));
        notify?.Invoke();
    }

    private void Save()
    {
        pending?.Dispose();
        pending = null;
        try
        {
            WorkbenchLayoutStore.Write(path, state);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning(UiLanguage.Format("SaveLayoutFailed", error.Message));
        }
    }
}
