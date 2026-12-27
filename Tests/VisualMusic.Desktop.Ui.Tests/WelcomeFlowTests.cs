using Avalonia.Headless.XUnit;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Studio;
using VisualMusic.Desktop.ViewModels;

namespace VisualMusic.Desktop.Ui.Tests;

public sealed class WelcomeFlowTests
{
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
