using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class WorkbenchStateTests
{
    [AvaloniaFact]
    public void ProjectViewMigratesOnceAndDoesNotRewritePreferencesWhileResizing()
    {
        var root = Directory.CreateTempSubdirectory("nv-project-view-");
        try
        {
            var path = Path.Combine(root.FullName, "settings.json");
            File.WriteAllText(path, """{"ProjectTwoColumns":true,"ProjectThumbnailSize":88}""");
            var host = new StudioHost(root.FullName);
            host.Configure(host.Settings);
            var preferences = File.ReadAllText(path);
            Assert.DoesNotContain("ProjectTwoColumns", preferences);
            Assert.DoesNotContain("ProjectThumbnailSize", preferences);
            var window = host.Create();
            try
            {
                var view = Assert.IsType<AssetTreeView>(window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Assets).Body.Content);
                Assert.True(view.Model.TwoColumns);
                Assert.Equal(88, view.Model.ThumbnailSize);
                view.Model.ThumbnailSize = 97;
                view.Model.TwoColumns = false;
            }
            finally
            {
                window.Close();
            }
            var reopened = new StudioHost(root.FullName);
            Assert.False(reopened.WindowState.ProjectTwoColumns);
            Assert.Equal(97, reopened.WindowState.ProjectThumbnailSize);
            Assert.Equal(preferences, File.ReadAllText(path));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public void WindowBoundsRestoreSeparatelyAndMaximizingRetainsNormalSize()
    {
        var root = Directory.CreateTempSubdirectory("nv-window-state-");
        try
        {
            var store = new WorkbenchStateStore(root.FullName);
            var window = new Window { Width = 590, Height = 360 };
            store.Track(window);
            try
            {
                window.Show();
                window.Position = new(24, 40);
                window.Width = 640;
                window.Height = 400;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                window.WindowState = WindowState.Maximized;
            }
            finally
            {
                window.Close();
            }
            var welcome = new Window { Width = 460, Height = 300 };
            store.Track(welcome, welcome: true);
            try
            {
                welcome.Show();
                welcome.Position = new(50, 70);
            }
            finally
            {
                welcome.Close();
            }
            var restored = new WorkbenchStateStore(root.FullName);
            var main = new Window();
            var home = new Window();
            try
            {
                restored.Track(main);
                restored.Track(home, welcome: true);
                Assert.Equal(WindowState.Maximized, main.WindowState);
                Assert.Equal(new PixelPoint(24, 40), main.Position);
                Assert.Equal(640, main.Width);
                Assert.Equal(400, main.Height);
                Assert.Equal(WindowState.Normal, home.WindowState);
                Assert.Equal(new PixelPoint(50, 70), home.Position);
                Assert.Equal(460, home.Width);
                Assert.Equal(300, home.Height);
            }
            finally
            {
                main.Close();
                home.Close();
            }
        }
        finally
        {
            root.Delete(true);
        }
    }
}
