using Avalonia.Headless.XUnit;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Startup;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.ViewModels;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class WelcomeFlowTests
{
    [AvaloniaFact]
    public async Task CorruptRecentKeepsWelcomeAndSelection()
    {
        var root = Directory.CreateTempSubdirectory("nv-corrupt-recent-");
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("broken"));
        File.WriteAllText(file.Path, "{");
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings.Opened(file));
        var model = new WelcomeViewModel(host) { Search = "broken" };
        var welcome = new WelcomeWindow { DataContext = model };
        try
        {
            welcome.Show();
            WindowHeaderAssertions.Check(welcome);
            Assert.True(welcome.Filter.Focus());
            welcome.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (welcome.IsVisible && !model.HasError)
            {
                await Task.Delay(15, timeout.Token);
                Dispatcher.UIThread.RunJobs();
            }
            Assert.True(welcome.IsVisible);
            Assert.True(model.HasError);
            Assert.Equal("broken", model.Search);
            Assert.Equal(file.Path, model.Selected?.Path);
            Assert.Equal(file.Path, Assert.Single(host.Settings.Recent).Path);
        }
        finally
        {
            welcome.Close();
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task OpensProjectFromDiskAndRemembersOnlyItsLocationInHistory()
    {
        var root = Directory.CreateTempSubdirectory("vm-ui-");
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("中文工程"));
        var host = new StudioHost(root.FullName);
        var window = host.Create(file.Path);
        try
        {
            var model = Assert.IsType<MainWindowViewModel>(window.DataContext);
            var attached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            model.PropertyChanged += (_, change) =>
            {
                if (change.PropertyName == nameof(MainWindowViewModel.Project))
                {
                    attached.TrySetResult();
                }
            };
            window.Show();
            await attached.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal(file.Document.Name, model.Project.Name);
            Assert.False(model.Modified);
            Assert.Equal(file.Path, Assert.Single(new StudioHost(root.FullName).Settings.Search("中文")).Path);
            host.Configure(host.Settings with { Recent = [] });
            Assert.True(File.Exists(file.Path));
        }
        finally
        {
            window.Close();
            root.Delete(true);
        }
    }
}
