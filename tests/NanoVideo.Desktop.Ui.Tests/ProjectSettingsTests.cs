using System.Xml.Linq;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ProjectSettingsTests
{
    [Fact]
    public void ProjectSettingsPreserveTheLatestTimelineAndOutputSettings()
    {
        var original = TimelineFiles.Prepare(new("Project.nvproj", ProjectDocument.CreateDefault("Project"))).Document;
        var settings = new ProjectSettingsViewModel(original) { Name = "Renamed" };
        var latest = TimelineFiles.Create(original, "Second") with
        {
            Width = 720, Height = 1280, FrameRate = new(30000, 1001), Range = new(1, 3),
            Export = new(true, HardwareMode.Gpu, false, HardwareMode.Cpu)
        };
        Assert.Equal(latest with { Name = "Renamed" }, settings.Build(latest));
    }

    [AvaloniaFact]
    public async Task EditingSettingsCanBeCancelledUndoneAndSavedPerProject()
    {
        var folder = Directory.CreateTempSubdirectory("vm-project-settings-");
        var window = App.CreateMainWindow();
        var host = new StudioHost(folder.FullName);
        var studio = new StudioController(window, host);
        var file = ProjectCreationService.Create(folder.FullName, ProjectDocument.CreateDefault("Original"));
        var preferences = host.Settings;
        try
        {
            studio.Attach(file);
            window.Show();
            var original = studio.Document;
            var projectMenu = window.Commands.Single(item => item.Id == "ProjectSettings");
            Assert.Equal("Edit", projectMenu.Group);
            Assert.Contains(window.Commands, item => item.Id == "Settings" && item.Group == "Edit");
            var request = Execute("ProjectSettings");
            var dialog = Assert.IsType<ProjectSettingsWindow>(Assert.Single(window.OwnedWindows));
            Render(dialog);
            dialog.NameField.Text = "Cancel this";
            dialog.CancelButton.RaiseEvent(new(Button.ClickEvent));
            await request;
            Assert.Same(original, studio.Document);

            request = Execute("ProjectSettings");
            dialog = Assert.IsType<ProjectSettingsWindow>(Assert.Single(window.OwnedWindows));
            Render(dialog);
            dialog.NameField.Text = "Renamed";
            dialog.NamespaceField.Text = "Show..Scripts";
            dialog.ApplyButton.RaiseEvent(new(Button.ClickEvent));
            Assert.True(dialog.IsVisible);
            Assert.NotEmpty(Assert.IsType<ProjectSettingsViewModel>(dialog.DataContext).Error);
            Assert.Same(original, studio.Document);
            dialog.NamespaceField.Text = "Show.Scripts";
            Assert.True(dialog.Categories.IsEffectivelyVisible);
            var branch = dialog.Categories.Items.Cast<TreeViewItem>()
                .Single(item => Equals(item.Header, UiLanguage.Get("Timeline")));
            dialog.Categories.SelectedItem = Assert.Single(branch.Items);
            Render(dialog);
            Assert.Same(dialog.ClipTab, dialog.Pages.SelectedItem);
            dialog.ImageLength.Value = 3.5m;
            dialog.TransitionLength.Value = 0.75m;
            dialog.ApplyButton.RaiseEvent(new(Button.ClickEvent));
            await request;
            Assert.Empty(window.OwnedWindows);
            Assert.Equal("Show.Scripts", studio.Document.ScriptNamespace);
            Assert.Equal("Renamed", studio.Document.Name);
            Assert.Equal(file.Path, studio.File!.Path);
            Assert.Same(preferences, host.Settings);

            await Execute("Undo");
            Assert.Equal(original.Name, studio.Document.Name);
            Assert.Equal(original.Defaults, studio.Document.Defaults);
            Assert.Equal(original.ScriptNamespace, studio.Document.ScriptNamespace);
            await Execute("Redo");
            var project = XDocument.Load(ScriptWorkspace.Export(studio.File!));
            Assert.Equal("Show.Scripts", Assert.Single(project.Descendants("RootNamespace")).Value);
            await Execute("Save");
            var reopened = ProjectStore.Open(file.Path).Document;
            Assert.Equal("Renamed", reopened.Name);
            Assert.Equal(3.5, reopened.Defaults.ImageSeconds);
            Assert.Equal(0.75, reopened.Defaults.TransitionSeconds);
            Assert.Equal("Show.Scripts", reopened.ScriptNamespace);
            Assert.Equal(original.FrameRate, reopened.FrameRate);
            Assert.Equal(original.ScriptNamespace, ProjectDocument.CreateDefault("Other").ScriptNamespace);

            Task Execute(string id) => Assert.IsAssignableFrom<IAsyncRelayCommand>(
                window.Commands.Single(item => item.Id == id).Command).ExecuteAsync(null);
        }
        finally
        {
            foreach (var owned in window.OwnedWindows.ToArray())
            {
                owned.Close();
            }
            studio.Attach(file);
            window.Close();
            folder.Delete(true);
        }
    }

    private static void Render(Window dialog)
    {
        Dispatcher.UIThread.RunJobs();
        dialog.UpdateLayout();
        using var frame = dialog.CaptureRenderedFrame();
        Assert.NotNull(frame);
    }
}
