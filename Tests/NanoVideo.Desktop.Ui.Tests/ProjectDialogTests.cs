using NanoVideo.Pipeline;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Startup;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ProjectDialogTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("vm-dialog-");

    [AvaloniaFact]
    public void WelcomeAndNewProjectUseActiveLanguageWithoutTranslatingNames()
    {
        var original = UiLanguage.Current;
        var host = Host();
        var file = Create("保存");
        host.Configure(host.Settings.Opened(file));
        try
        {
            foreach (var pack in UiLanguage.Packs)
            {
                UiLanguage.Use(pack.LanguageID);
                var recent = new WelcomeViewModel(host);
                var welcome = new WelcomeWindow { DataContext = recent };
                var draft = new NewProjectViewModel(host, file.Document, null, false);
                var setup = new NewProjectDialog(draft);
                try
                {
                    welcome.Show();
                    setup.Show();
                    Dispatcher.UIThread.RunJobs();
                    Assert.Equal(pack.Strings["WelcomeTitle"], welcome.Title);
                    Assert.Equal(pack.Strings["OpenSelectedProject"], welcome.OpenSelected.Content);
                    Assert.Equal("保存", Assert.Single(recent.Visible).Name);
                    Assert.Equal(pack.Strings["NewProjectTitle"], setup.Title);
                    Assert.Contains(setup.GetVisualDescendants().OfType<TextBlock>(),
                        label => label.IsVisible && label.Text == pack.Strings["FirstTimeline"]);
                    Assert.Equal(pack.Strings["UntitledProject"], draft.Name);
                    Assert.Equal(pack.Strings["CreateProject"], setup.Submit.Content);
                    var size = Assert.Single(setup.FormatEditor.GetVisualDescendants().OfType<VectorEditor>());
                    Assert.Equal(("X", "Y"), (size.XLabel.Text, size.YLabel.Text));
                    size.XLabel.Input.Text = "1280";
                    size.YLabel.Input.Text = "720";
                    Assert.Equal(("1280", "720"), (draft.Width, draft.Height));
                    draft.Rate = "1/0";
                    Assert.Equal(pack.Strings["InvalidFrameRate"], draft.Error);
                    var copy = new NewProjectViewModel(host, file.Document, file, true);
                    Assert.Equal(UiLanguage.Format("ProjectCopyName", "保存"), copy.Name);
                }
                finally
                {
                    setup.Close();
                    welcome.Close();
                }
            }
        }
        finally
        {
            UiLanguage.Use(original);
        }
    }

    [AvaloniaFact]
    public async Task WelcomeSearchPinRemoveAndOpenPreserveTheProject()
    {
        var host = Host();
        var track = Create("序曲");
        var suite = Create("弦乐组曲");
        host.Configure(host.Settings.Opened(suite).Opened(track) with
        {
            Recent = [new(track.Path, track.Document.Name, false), new(suite.Path, suite.Document.Name, false),
                new(Path.Combine(directory.FullName, "missing.nvproj"), "旧工程", false)]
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
            var setup = Assert.IsType<NewProjectDialog>(Assert.Single(home.OwnedWindows));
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
            Assert.Empty(studio.Document.Graphs);
            Assert.Empty(studio.Document.Sequence.Tracks);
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
            var clip = Assert.Single(Assert.Single(file.Document.Sequence.Tracks).Clips);
            Assert.Equal(audio.Id, clip.AssetId);
            Assert.Equal(.1, clip.Duration, 3);
            Assert.True(File.Exists(AssetCatalog.Resolve(file, audio)));
            using var pipeline = await FramePipeline.LoadAsync(file, TestContext.Current.CancellationToken);
            Assert.Equal(.1, pipeline.Duration, 3);
            Assert.True(pipeline.Mix.HasAudio);
            Assert.Equal(.1, pipeline.TrackLength(audio.Id), 3);
        }
        finally
        {
            dialog.Close();
            owner.Close();
        }
    }

    [AvaloniaFact]
    public async Task VoyageIsOptInAndCanBeCreatedWithoutCodeOrWithTheProgrammingExamples()
    {
        var host = Host();
        var original = ProjectDocument.CreateDefault("Empty");
        var model = new NewProjectViewModel(host, original, null, false);
        var dialog = new NewProjectDialog(model);
        try
        {
            dialog.Show();
            Assert.True(model.Selected!.Blank);
            var voyage = Assert.Single(model.Choices, item => item.Example);
            model.Audio = Path.Combine(directory.FullName, "missing.wav");
            Assert.False(model.CanCreate);
            dialog.Templates.SelectedItem = voyage;
            Render(dialog, "voyage");
            Assert.True(dialog.PreviewBox.IsVisible);
            Assert.NotNull(dialog.Thumbnail.Source);
            Assert.False(dialog.AudioEditor.IsVisible);
            Assert.False(dialog.FormatEditor.IsVisible);
            Assert.True(dialog.IncludeCode.IsVisible);
            Assert.False(model.IncludeCode);
            Assert.Equal(NightVoyage.Name, model.Name);
            Assert.True(model.CanCreate);
            model.Selected = model.Choices.Single(item => item.Blank);
            Assert.Equal(UiLanguage.Get("UntitledProject"), model.Name);
            model.Selected = voyage;
            var ordinary = await model.CreateAsync();
            Assert.NotNull(ordinary);
            Assert.Empty(ordinary.Document.Scripts);
            Assert.Equal(4, ordinary.Document.Timelines.Length);
            Assert.False(model.Busy);
            model.Name = "Second";
            dialog.IncludeCode.IsChecked = true;
            var advanced = await model.CreateAsync();
            Assert.NotNull(advanced);
            Assert.Contains(advanced.Document.Scripts, script => script.Label == "Pulse");
            Assert.Contains(advanced.Document.Scripts, script => script.Label == "Chapters");
            Assert.DoesNotContain(new NewProjectViewModel(host, ordinary.Document, ordinary, true).Choices, item => item.Example);
            model.Selected = model.Choices.Single(item => item.Blank);
            Render(dialog);
            Assert.Equal("Second", model.Name);
            Assert.True(dialog.AudioEditor.IsVisible);
            Assert.False(dialog.PreviewBox.IsVisible);
            Assert.True(model.HasError);
        }
        finally
        {
            dialog.Close();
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
        Assert.Empty(file.Document.Graphs);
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
            Assert.Empty(duplicate.Document.Graphs);
            Assert.NotEqual(file.Path, duplicate.Path);
        }
        finally
        {
            dialog.Close();
        }
    }

    [AvaloniaFact]
    public async Task OpeningProjectWaitsForExactSpectrumAndReusesItOnReopen()
    {
        var path = Path.Combine(directory.FullName, "静音.wav");
        WriteSilence(path);
        var input = NodeCatalog.Create("Audio", 0, 0);
        var spectrum = NodeCatalog.Create("DualSpectrum", 250, 0);
        var bars = NodeCatalog.Create("Bars", 500, 0);
        var output = Subgraphs.Port(false, "画面输出", "Layer", 750, 0);
        var graph = new GraphAsset(Guid.NewGuid(), "频谱", new([input, spectrum, bars, output],
        [
            new(input.Id, "audio", spectrum.Id, "audio"), new(spectrum.Id, "series", bars.Id, "series"),
            new(bars.Id, "layer", output.Id, "value")
        ])) { Kind = GraphKind.Generator };
        var clip = new Clip(Guid.NewGuid(), "双窗", ClipKind.Effect, 0, .1) { Generator = new(Guid.NewGuid(), graph.Id) };
        var project = ProjectDocument.CreateDefault("双窗频谱") with
        {
            Graphs = [graph],
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "画面", TrackKind.Standard) { Clips = [clip] }] }
        };
        var file = ProjectCreationService.Create(directory.FullName, project, masterAudio: path, masterDuration: .1);
        var audio = file.Document.Sequence.Tracks.Single(t => t.Clips.Any(c => c.Kind == ClipKind.Audio));
        var generator = clip.Generator! with { Bindings = new() { [input.Id.ToString("N")] = audio.Id } };
        var visual = project.Sequence.Tracks[0] with { Clips = [clip with { Generator = generator }] };
        file = ProjectStore.Persist(file with
        {
            Document = file.Document with { Sequence = new() { Tracks = [visual, audio] } }
        });
        var window = App.CreateMainWindow();
        var host = Host();
        var studio = new StudioController(window, host);
        var panel = Assert.IsType<TimelinePanel>(window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Timeline).Body.Content);
        var model = Assert.IsType<PlaybackViewModel>(panel.DataContext);
        var stages = new System.Collections.Concurrent.ConcurrentQueue<StudioTaskProgress>();
        host.Tasks.Changed += (_, _) =>
        {
            foreach (var task in host.Tasks.GetSnapshots().Where(t => t.Name == "Tasks.Preview" && !t.IsFinished))
            {
                stages.Enqueue(task.Progress);
            }
        };
        try
        {
            window.Show();
            await OpenAsync();
            Assert.Contains(stages, item => item is { Stage: "ComputingSpectrum", Fraction: 1 });
            Assert.Contains(stages, item => item is { Stage: "NormalizingSpectrum", Fraction: null });
            Assert.Contains(stages, item => item is { Stage: "SavingSpectrum", Fraction: null });
            Assert.Single(Directory.GetFiles(Path.Combine(file.DirectoryPath, "caches", "spectrum"), "*.spectrum"));
            stages.Clear();
            await OpenAsync();
            Assert.Contains(stages, item => item.Stage == "CheckingSpectrum");
            Assert.DoesNotContain(stages, item => item.Stage == "DecodingStereo");
            Assert.Equal(2, host.Tasks.GetSnapshots().Count);
            Assert.All(host.Tasks.GetSnapshots(), task => Assert.Equal(StudioTaskState.Succeeded, task.State));
        }
        finally
        {
            window.Close();
        }

        async Task OpenAsync()
        {
            studio.Attach(file);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (!model.CanPlay)
            {
                await Task.Delay(20, timeout.Token);
            }
            Render(window);
            Assert.Empty(model.Status);
            Assert.Empty(model.EmptyPreview);
            Assert.Null(model.PreviewTask);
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
        ProjectCreationService.Create(directory.FullName, ProjectDocument.CreateDefault(name));

    private static void Render(Window window, string? name = null)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        using var image = window.CaptureRenderedFrame();
        Assert.NotNull(image);
        if (name is not null && Environment.GetEnvironmentVariable("NANOVIDEO_DIALOG_CAPTURES") is { } path)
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
