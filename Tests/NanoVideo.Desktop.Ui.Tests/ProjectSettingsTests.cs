using System.Xml.Linq;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ProjectSettingsTests
{
    [AvaloniaFact]
    public void ExportControlPreservesIndependentModesAndCancelsWithoutMutation()
    {
        var original = new ExportSettings(EncodeMode: HardwareMode.Gpu);
        var model = new ExportOptionsViewModel(original);
        var view = new ExportOptionsView { DataContext = model };
        var dialog = new Window { Content = view };
        try
        {
            dialog.Show();
            Render(dialog);
            Assert.NotNull(view.Encoder.Template);
            Assert.NotNull(view.Decoder.Template);
            Assert.True(view.Encoder.Bounds.Height > 0 && view.Decoder.Bounds.Height > 0);
            Assert.Equal((int)HardwareMode.Gpu, view.Encoder.SelectedIndex);
            Assert.Equal((int)HardwareMode.Auto, view.Decoder.SelectedIndex);
            view.Encoder.SelectedIndex = (int)HardwareMode.Auto;
            view.Decoder.SelectedIndex = (int)HardwareMode.Cpu;
            Assert.Equal(new ExportSettings(DecodeMode: HardwareMode.Cpu), model.Build());
            Assert.Equal(HardwareMode.Gpu, original.EncodeMode);
        }
        finally
        {
            dialog.Close();
        }
    }

    [Fact]
    public void TimelineChangesPreserveTheOtherTimelineAndLatestProjectContent()
    {
        var original = TimelineFiles.Prepare(new("Project.nvproj", ProjectDocument.CreateDefault("Project"))).Document;
        var active = TimelineFiles.Create(original, "Second");
        var settings = new ProjectSettingsViewModel(active);
        Assert.Equal(active, settings.Build(active));
        settings.Width = "1281";
        Assert.Null(settings.Build(active));
        Assert.Equal(1, settings.Page);
        settings.Width = "1280";
        settings.Height = "720";
        settings.Rate = "30000/0";
        Assert.Null(settings.Build(active));
        settings.Rate = "30000/1001";
        settings.Export.Codec = 1;
        settings.Export.DecodeMode = (int)HardwareMode.Cpu;
        settings.Export.EncodeMode = (int)HardwareMode.Gpu;
        settings.Export.CopyCompatibleAudio = false;
        var latest = active with { Range = new(1, 3) };
        var updated = Assert.IsType<ProjectDocument>(settings.Build(latest));
        Assert.Equal(latest.Range, updated.Range);
        Assert.Equal((1280, 720, new FrameRate(30000, 1001)), (updated.Width, updated.Height, updated.FrameRate));
        Assert.Equal(new ExportSettings(true, HardwareMode.Gpu, false, HardwareMode.Cpu), updated.Export);
        var first = TimelineFiles.Select(updated, original.TimelineId);
        Assert.Equal((original.Width, original.Height, original.FrameRate, original.Export),
            (first.Width, first.Height, first.FrameRate, first.Export));
        Assert.Null(settings.Build(first));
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
            dialog.Pages.SelectedIndex = 1;
            Render(dialog);
            dialog.RateField.Text = "24000/1001";
            dialog.ApplyButton.RaiseEvent(new(Button.ClickEvent));
            await request;
            Assert.Empty(window.OwnedWindows);
            Assert.Equal("Show.Scripts", studio.Document.ScriptNamespace);
            Assert.Equal("Renamed", studio.Document.Name);
            Assert.Equal(file.Path, studio.File!.Path);
            Assert.Same(preferences, host.Settings);

            await Execute("Undo");
            Assert.Equal(original.Name, studio.Document.Name);
            Assert.Equal(original.ScriptNamespace, studio.Document.ScriptNamespace);
            await Execute("Redo");
            var project = XDocument.Load(ScriptWorkspace.Export(studio.File!));
            Assert.Equal("Show.Scripts", Assert.Single(project.Descendants("RootNamespace")).Value);
            await Execute("Save");
            var reopened = ProjectStore.Open(file.Path).Document;
            Assert.Equal("Renamed", reopened.Name);
            Assert.Equal("Show.Scripts", reopened.ScriptNamespace);
            Assert.Equal(new FrameRate(24000, 1001), reopened.FrameRate);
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
