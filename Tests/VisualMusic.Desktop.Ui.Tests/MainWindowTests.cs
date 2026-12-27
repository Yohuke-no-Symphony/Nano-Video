using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.ViewModels;

namespace VisualMusic.Desktop.Ui.Tests;

public sealed class MainWindowTests
{
    [AvaloniaFact]
    public void StartupWindowShowsTheDefaultProjectAndRenders()
    {
        var window = App.CreateMainWindow();
        try
        {
            window.Show();
            using var frame = window.CaptureRenderedFrame();

            Assert.NotNull(frame);
            Assert.True(frame.PixelSize.Width > 0 && frame.PixelSize.Height > 0);
            Assert.Equal("未命名工程 — Visual Music", window.Title);
            Assert.Equal("未命名工程", window.ProjectName.Text);
            Assert.Equal("1920 × 1080", window.CanvasSize.Text);
            Assert.Equal("60 fps", window.FrameRate.Text);
            Assert.True(window.ProjectName.Bounds.Right < window.CanvasSize.Bounds.Left);
            Assert.True(window.CanvasSize.Bounds.Right < window.FrameRate.Bounds.Left);
        }
        finally
        {
            window.Close();
        }

        Assert.False(window.IsVisible);
    }

    [AvaloniaFact]
    public void ReplacingProjectRefreshesTheWindowAndKeepsMetricsVisibleAtMinimumWidth()
    {
        var window = App.CreateMainWindow();
        try
        {
            window.Width = window.MinWidth;
            window.Show();
            var viewModel = Assert.IsType<MainWindowViewModel>(window.DataContext);
            var project = new ProjectDocument("一份名称较长的工程 · Visual Music 竖屏画布测试", 1080, 1920, new(30000, 1001));
            viewModel.Project = project;
            window.UpdateLayout();

            Assert.Equal($"{project.Name} — Visual Music", window.Title);
            Assert.Equal(project.Name, window.ProjectName.Text);
            Assert.Equal("1080 × 1920", window.CanvasSize.Text);
            Assert.Equal($"{29.97m} fps", window.FrameRate.Text);
            Assert.True(window.ProjectName.Bounds.Right < window.CanvasSize.Bounds.Left);
            Assert.True(window.FrameRate.Bounds.Right <= window.ClientSize.Width);
        }
        finally
        {
            window.Close();
        }
    }
}
