using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using VisualMusic.Application.Library;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Playback;
using VisualMusic.Desktop.Startup;
using VisualMusic.Desktop.Studio;
using VisualMusic.Graph;

namespace VisualMusic.Desktop.Ui.Tests;

public sealed class ProjectDialogTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("vm-dialog-");

    [AvaloniaFact]
    public async Task WelcomeSearchPinRemoveAndOpenPreserveTheProject()
    {
        var host = Host();
        var track = Create("序曲");
        var suite = Create("弦乐组曲");
        host.Configure(host.Settings.Opened(suite).Opened(track) with
        {
            Recent = [new(track.Path, track.Document.Name, false), new(suite.Path, suite.Document.Name, false),
                new(Path.Combine(directory.FullName, "missing.vmusic"), "旧工程", false)]
        });
        WelcomeViewModel model = new(host);
        Window owner = new();
        owner.Show();
        var dialog = new WelcomeWindow { DataContext = model };
        try
        {
            var result = dialog.ShowDialog<string?>(owner);
            Render(dialog);
            model.Update(model.Visible[1], false);
            Render(dialog, "recent");
            Assert.True(model.Visible[0].Pinned);
            Assert.Equal(suite.Path, model.Visible[0].Path);
            Assert.True(Host().Settings.Recent.Single(entry => entry.Path == suite.Path).Pinned);
            dialog.Filter.Text = "missing";
            Assert.True(Assert.Single(model.Visible).Missing);
            Assert.False(dialog.OpenSelected.IsEnabled);
            dialog.Filter.Text = "序曲";
            model.Update(Assert.Single(model.Visible), true);
            Assert.True(model.Empty);
            Assert.True(File.Exists(track.Path));
            dialog.Filter.Text = "组曲";
            Render(dialog);
            Assert.Equal(suite.Path, model.Selected!.Path);
            Click(dialog, dialog.OpenSelected);
            Assert.Equal(suite.Path, await result.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken));
        }
        finally
        {
            dialog.Close();
            owner.Close();
        }
    }

    [AvaloniaFact]
    public async Task EmptyWelcomeStartsNewProjectAndReturnsToTheWorkbench()
    {
        var host = Host();
        var window = App.CreateMainWindow();
        StudioController studio = new(window, host);
        try
        {
            window.Show();
            var task = studio.WelcomeAsync();
            var home = Assert.IsType<WelcomeWindow>(Assert.Single(window.OwnedWindows));
            Render(home, "empty");
            Assert.False(home.OpenSelected.IsEnabled);
            Click(home, home.NewProject);
            Dispatcher.UIThread.RunJobs();
            var setup = Assert.IsType<NewProjectDialog>(Assert.Single(window.OwnedWindows));
            Render(setup, "new");
            setup.ProjectName.Text = "分数帧率";
            setup.FrameRateInput.Text = "30/0";
            Assert.False(setup.Submit.IsEnabled);
            setup.FrameRateInput.Text = "30000/1001";
            Render(setup);
            Click(setup, setup.Submit);
            await task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.NotNull(studio.File);
            Assert.Equal(new FrameRate(30000, 1001), studio.Document.FrameRate);
            Assert.Equal("分数帧率", studio.Document.Name);
            Assert.NotEmpty(studio.Document.Graph!.Nodes);
            Assert.Equal(studio.File.Path, Assert.Single(host.Settings.Recent).Path);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ScrolledTemplateAndOptionalMasterLoadThePlaybackPipeline()
    {
        var host = Host();
        host.Configure(host.Settings with { LinkAudio = false });
        var catalog = new LibraryCatalog(host.DirectoryPath);
        var project = Create("工程模板");
        LibraryEntry? preset = null;
        for (var i = 1; i <= 12; i++)
        {
            preset = catalog.SaveTemplate($"测试工程 {i:D2}", project);
        }
        var model = new NewProjectViewModel(host, project.Document, null, false, preset);
        var owner = new Window();
        owner.Show();
        var dialog = new NewProjectDialog(model);
        try
        {
            var result = dialog.ShowDialog<ProjectFile?>(owner);
            Render(dialog);
            Assert.Equal(preset, model.Selected!.Template);
            Assert.True(dialog.Templates.ItemCount > 12);
            Assert.NotNull(dialog.Templates.ContainerFromItem(model.Selected));
            Assert.False(dialog.FormatEditor.IsVisible);
            dialog.AudioPath.Text = "missing.wav";
            Assert.False(dialog.Submit.IsEnabled);
            var path = Path.Combine(directory.FullName, "主音轨.wav");
            WriteSilence(path);
            dialog.AudioPath.Text = path;
            Render(dialog, "templates");
            Assert.True(dialog.Submit.IsEnabled);
            Click(dialog, dialog.Submit);
            var file = await result.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.NotNull(file);
            var audio = Assert.Single(file.Document.Assets);
            Assert.Equal(audio.Id, file.Document.MasterId);
            Assert.False(audio.Linked);
            Assert.True(File.Exists(AssetCatalog.Resolve(file, audio)));
            using var pipeline = await FramePipeline.LoadAsync(file, TestContext.Current.CancellationToken);
            Assert.Equal(.1, pipeline.Duration, 3);
            Assert.Equal(AssetCatalog.Resolve(file, audio), pipeline.MasterPath);
        }
        finally
        {
            dialog.Close();
            owner.Close();
        }
    }

    [AvaloniaFact]
    public async Task BlankAndCopyModesPreserveEmptyGraphAndPreventOverwrite()
    {
        var host = Host();
        var model = new NewProjectViewModel(host, ProjectDocument.CreateDefault("空白"), null, false);
        model.Selected = model.Choices.Single(choice => choice.Blank);
        model.Name = "../invalid";
        Assert.False(model.CanCreate);
        model.Name = "空白";
        var file = await model.CreateAsync();
        Assert.NotNull(file);
        Assert.Empty(file.Document.Graph!.Nodes);
        Assert.Null(await model.CreateAsync());
        Assert.True(model.HasError);
        var copy = new NewProjectViewModel(host, file.Document, file, true);
        var dialog = new NewProjectDialog(copy);
        try
        {
            dialog.Show();
            Render(dialog, "copy");
            Assert.False(dialog.AudioEditor.IsVisible);
            Assert.False(dialog.FormatEditor.IsVisible);
            var duplicate = await copy.CreateAsync();
            Assert.NotNull(duplicate);
            Assert.Empty(duplicate.Document.Graph!.Nodes);
            Assert.NotEqual(file.Path, duplicate.Path);
        }
        finally
        {
            dialog.Close();
        }
    }

    private static void WriteSilence(string path)
    {
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write("RIFF"u8);
        writer.Write(1636);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(8000);
        writer.Write(16000);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(1600);
        writer.Write(new byte[1600]);
    }

    private StudioHost Host()
    {
        var host = new StudioHost(directory.FullName);
        host.Configure(host.Settings with { Workspace = directory.FullName });
        return host;
    }

    private ProjectFile Create(string name) =>
        ProjectCreationService.Create(directory.FullName, ProjectDocument.CreateDefault(name) with { Graph = NodeCatalog.Default() });

    private static void Render(Window window, string? name = null)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        using var image = window.CaptureRenderedFrame();
        Assert.NotNull(image);
        if (name is not null && Environment.GetEnvironmentVariable("VISUAL_MUSIC_DIALOG_CAPTURES") is { } path)
        {
            image.Save(Path.Combine(path, name + ".png"), PngBitmapEncoderOptions.Default);
        }
    }

    private static void Click(Window owner, Button button)
    {
        var point = button.TranslatePoint(new Rect(button.Bounds.Size).Center, owner)!.Value;
        owner.MouseDown(point, MouseButton.Left);
        owner.MouseUp(point, MouseButton.Left);
    }

    public void Dispose() => directory.Delete(true);
}
