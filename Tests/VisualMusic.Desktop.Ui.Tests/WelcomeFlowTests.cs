using Avalonia.Headless.XUnit;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Studio;
using VisualMusic.Desktop.ViewModels;

namespace VisualMusic.Desktop.Ui.Tests;

public sealed class WelcomeFlowTests
{
    [AvaloniaFact]
    public void OpensProjectFromDiskAndRemembersOnlyItsLocationInHistory()
    {
        var root = Directory.CreateTempSubdirectory("vm-ui-");
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("中文工程"));
        var host = new StudioHost(root.FullName);
        var window = host.Create(file.Path);
        try
        {
            window.Show();
            var model = Assert.IsType<MainWindowViewModel>(window.DataContext);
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
