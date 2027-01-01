using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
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
using NanoVideo.Media;
using NanoVideo.Pipeline;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ProjectDialogTests : IDisposable
{
    private const string VIDEO = "VideoEffects";
    private const string MUSIC = "MusicVisualization";
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("vm-dialog-");

    [Theory]
    [InlineData("NightMelody", "NM")]
    [InlineData("Midnight Symphony", "MS")]
    [InlineData("XMLParser", "XP")]
    [InlineData("春夜", "春夜")]
    [InlineData("中文 Project 123", "中P")]
    [InlineData(" 🌟🚀✨ ", "🌟🚀")]
    [InlineData("Cafe\u0301", "CA")]
    [InlineData("", "?")]
    public void ProjectBadgesUseWordStartsOrTwoTextElements(string name, string expected)
    {
        Assert.Equal(expected, new RecentProjectIcon(name).Initials);
    }

    [AvaloniaFact]
    public void RecentProjectColorsFollowTheNameAndWindowThemeAcrossGroups()
    {
        var one = Create("First");
        var two = Create("Second");
        var host = Host();
        host.Configure(host.Settings with
        {
            Recent = [new(one.Path, "Alpha Beta", true), new(two.Path, " Alpha Beta ", false),
                new(Path.Combine(directory.FullName, "Missing.nvproj"), "Broken", false)]
        });
        var window = new WelcomeWindow { DataContext = new WelcomeViewModel(host) };
        try
        {
            window.Show();
            foreach (var dark in new[] { false, true })
            {
                window.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
                Render(window);
                var badges = window.Recent.GetVisualDescendants().OfType<Border>().Where(b => b.Name == "ProjectIcon").ToArray();
                Assert.Equal(3, badges.Length);
                var expected = dark ? new HslColor(1, 299, .38, .32) : new HslColor(1, 299, .5, .82);
                foreach (var badge in badges)
                {
                    var row = Assert.IsType<RecentProjectRow>(badge.DataContext);
                    var shade = row.Missing ? dark ? Colors.DimGray : Colors.Gainsboro : expected.ToRgb();
                    Assert.Equal(shade, Assert.IsAssignableFrom<ISolidColorBrush>(badge.Background).Color);
                    var title = Assert.Single(badge.GetVisualDescendants().OfType<TextBlock>());
                    Assert.Equal(row.Missing ? "BR" : "AB", title.Text);
                    Assert.Equal(dark ? Colors.White : Colors.Black, Assert.IsAssignableFrom<ISolidColorBrush>(title.Foreground).Color);
                }
            }
            Assert.Equal(Assert.IsAssignableFrom<ISolidColorBrush>(new RecentProjectIcon("Café").Dark).Color,
                Assert.IsAssignableFrom<ISolidColorBrush>(new RecentProjectIcon("Cafe\u0301").Dark).Color);
        }
        finally
        {
            window.Close();
        }
    }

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
                    var heading = Assert.Single(welcome.Recent.GetVisualDescendants().OfType<TextBlock>(),
                        text => text.Classes.Contains("section"));
                    Assert.Equal(pack.Strings["RecentProjects"], heading.Text);
                    Assert.DoesNotContain(welcome.GetVisualDescendants().OfType<Button>(), button => button.IsDefault);
                    Assert.Equal("保存", Assert.Single(recent.Visible).Name);
                    Assert.Equal(pack.Strings["NewProjectTitle"], setup.Title);
                    Assert.Null(setup.FindControl<Control>("AudioEditor"));
                    Assert.Null(setup.FindControl<TextBox>("AudioPath"));
                    Assert.Equal(2, setup.Sections.Count);
                    foreach (var category in new[] { VIDEO, MUSIC })
                    {
                        var section = setup.Section(category);
                        var list = setup.ChoiceList(category);
                        var title = pack.Strings["TemplateCategory." + category];
                        Assert.False(section.IsExpanded);
                        Assert.False(section.BodyHost.IsVisible);
                        AssertCentered(section);
                        section.IsExpanded = true;
                        AssertCentered(section);
                        section.IsExpanded = false;
                        Assert.Equal(title, AutomationProperties.GetName(section.InspectorSectionToggle));
                        Assert.Equal(title, AutomationProperties.GetName(list));
                        Assert.Equal(category == VIDEO ? 4 : 8, list.ItemCount);
                        Assert.All(list.Items.OfType<ProjectChoice>(), choice => Assert.Equal(category, choice.Template?.TemplateCategory));
                    }
                    Assert.Same(setup.Templates, setup.ChoiceList(""));
                    Assert.Equal(2, setup.Templates.ItemCount);
                    Assert.True(draft.GeneralChoices[0].Blank);
                    Assert.True(draft.GeneralChoices[1].Example);
                    foreach (var choice in draft.Choices.Where(item => item.Template is not null))
                    {
                        var fileName = Path.GetFileNameWithoutExtension(choice.Template!.Path);
                        Assert.Equal(pack.Strings[fileName["Builtin.".Length..]], choice.Name);
                    }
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

        static void AssertCentered(InspectorSection section)
        {
            section.UpdateLayout();
            var toggle = section.InspectorSectionToggle;
            var caption = section.Caption.TranslatePoint(new Rect(section.Caption.Bounds.Size).Center, toggle)!.Value;
            var arrow = section.Arrow.TranslatePoint(new Rect(section.Arrow.Bounds.Size).Center, toggle)!.Value;
            Assert.InRange(Math.Abs(caption.Y - arrow.Y), 0, 0.5);
            Assert.InRange(Math.Abs(caption.Y - toggle.Bounds.Height / 2), 0, 1);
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
            Button Pin(string path) => dialog.Recent.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Classes.Contains("pin") && button.DataContext is RecentProjectRow row && row.Path == path);
            Click(dialog, Pin(suite.Path));
            Render(dialog, "recent");
            Assert.Equal([UiLanguage.Get("PinnedProjects"), UiLanguage.Get("RecentProjects")],
                dialog.Recent.GetVisualDescendants().OfType<TextBlock>().Where(text => text.Classes.Contains("section"))
                    .Select(text => text.Text));
            Assert.All(dialog.Recent.GetVisualDescendants().OfType<ListBoxItem>()
                .Where(item => item.DataContext is RecentProjectHeading), item => Assert.False(item.IsEnabled));
            Assert.All(dialog.Recent.GetVisualDescendants().OfType<Button>().Where(b => b.DataContext is RecentProjectRow),
                button => Assert.Contains("pin", button.Classes));
            Assert.True(model.Visible[0].Pinned);
            Assert.Equal(suite.Path, model.Visible[0].Path);
            Assert.True(Host().Settings.Recent.Single(entry => entry.Path == suite.Path).Pinned);
            dialog.Filter.Text = "missing";
            Assert.True(Assert.Single(model.Visible).Missing);
            Assert.False(model.CanOpen);
            Assert.False(Assert.Single(model.Items.OfType<RecentProjectHeading>()).Pinned);
            dialog.Filter.Text = "序曲";
            model.Update(Assert.Single(model.Visible), true);
            Assert.True(model.Empty);
            Assert.Empty(model.Items);
            Assert.True(File.Exists(track.Path));
            dialog.Filter.Text = "组曲";
            Render(dialog);
            Assert.Equal(suite.Path, model.Selected!.Path);
            Assert.True(Assert.Single(model.Items.OfType<RecentProjectHeading>()).Pinned);
            Click(dialog, Pin(suite.Path));
            Render(dialog);
            Assert.False(Assert.Single(model.Items.OfType<RecentProjectHeading>()).Pinned);
            Assert.Equal(suite.Path, model.Selected!.Path);
            Assert.True(dialog.Filter.Focus());
            dialog.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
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
            Assert.Empty(home.Recent.Items);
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
            Assert.Empty(studio.Document.Assets);
            Assert.Equal(studio.File.Path, Assert.Single(host.Settings.Recent).Path);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task MusicTemplatesExpandFromTheKeyboardAndKeepOneSelectionAndPreview()
    {
        var host = Host();
        var draft = new NewProjectViewModel(host, ProjectDocument.CreateDefault("Blank"), null, false);
        var dialog = new NewProjectDialog(draft) { Width = 732, Height = 390 };
        try
        {
            dialog.Show();
            Render(dialog);
            Assert.True(draft.Selected!.Blank);
            var section = dialog.Section(MUSIC);
            var header = section.InspectorSectionToggle;
            var music = dialog.ChoiceList(MUSIC);
            Assert.True(header.Focus());
            dialog.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
            Render(dialog);
            Assert.True(music.IsEffectivelyVisible);
            Assert.False(dialog.Section(VIDEO).IsExpanded);
            Assert.True(draft.Selected.Blank);
            dialog.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
            Render(dialog);
            Assert.Equal(0, music.SelectedIndex);
            Assert.Null(dialog.Templates.SelectedItem);
            Assert.Same(music.SelectedItem, draft.Selected);
            dialog.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
            Assert.Equal(1, music.SelectedIndex);
            dialog.KeyPress(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp, null);
            Assert.Equal(0, music.SelectedIndex);
            var choice = draft.Selected;
            dialog.KeyPress(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp, null);
            Assert.True(header.IsFocused);
            dialog.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
            Assert.False(music.IsEffectivelyVisible);
            Assert.Same(choice, draft.Selected);
            Click(dialog, header);
            Render(dialog);
            Assert.True(section.IsExpanded);
            Assert.Same(choice, music.SelectedItem);
            dialog.Templates.SelectedIndex = 0;
            Render(dialog);
            Assert.Null(music.SelectedItem);
            Assert.True(draft.Selected!.Blank);
            Assert.False(dialog.PreviewBox.IsVisible);
            Assert.True(dialog.FormatEditor.IsVisible);
            Assert.True(draft.CanCreate);
            var file = await draft.CreateAsync();
            Assert.NotNull(file);
            Assert.Empty(file.Document.Sequence.Tracks);
            Assert.Empty(file.Document.Assets);
        }
        finally
        {
            dialog.Close();
        }
    }

    [AvaloniaFact]
    public async Task AllBuiltinsAreSelectableAndSwitchingBackFromMusicCreatesOnlyTheChosenVideoTemplate()
    {
        var draft = new NewProjectViewModel(Host(), ProjectDocument.CreateDefault("Blank"), null, false);
        var dialog = new NewProjectDialog(draft);
        try
        {
            dialog.Show();
            Render(dialog);
            var videos = dialog.ChoiceList(VIDEO);
            var music = dialog.ChoiceList(MUSIC);
            Assert.Equal(4, videos.ItemCount);
            Assert.Equal(8, music.ItemCount);
            Click(dialog, dialog.Section(VIDEO).InspectorSectionToggle);
            Render(dialog);
            Assert.True(videos.IsEffectivelyVisible);
            Assert.Equal(new[] { "VideoCinema", "VideoSnow", "VideoWipe", "VideoVertical" }.Select(UiLanguage.Get),
                videos.Items.OfType<ProjectChoice>().Select(choice => choice.Name));
            foreach (var choice in videos.Items.OfType<ProjectChoice>())
            {
                videos.SelectedItem = choice;
                Assert.Same(choice, draft.Selected);
                Assert.Equal(UiLanguage.Get("VideoReplaceHint"), draft.TemplateHint);
                Assert.Null(music.SelectedItem);
                Assert.Null(dialog.Templates.SelectedItem);
                Assert.False(dialog.Section(MUSIC).IsExpanded);
            }
            Click(dialog, dialog.Section(MUSIC).InspectorSectionToggle);
            Render(dialog);
            Assert.True(music.IsEffectivelyVisible);
            foreach (var choice in music.Items.OfType<ProjectChoice>())
            {
                music.SelectedItem = choice;
                Assert.Same(choice, draft.Selected);
                Assert.False(draft.HasTemplateHint);
                Assert.Null(videos.SelectedItem);
                Assert.Null(dialog.Templates.SelectedItem);
            }
            await WaitForThumbnailAsync(dialog, draft);
            var video = videos.Items.OfType<ProjectChoice>().First();
            videos.SelectedItem = video;
            Assert.Null(music.SelectedItem);
            Assert.Same(video, draft.Selected);
            var preview = await WaitForThumbnailAsync(dialog, draft);
            Render(dialog, "video-template");
            Assert.True(dialog.Submit.IsEnabled);
            var created = await draft.CreateAsync();
            Assert.NotNull(created);
            var file = ProjectStore.Open(created.Path);
            Assert.Equal(video.Name, file.Document.TimelineName);
            Assert.Empty(file.Document.Assets);
            var clips = file.Document.Sequence.Tracks.SelectMany(track => track.Clips).ToArray();
            Assert.Contains(clips, clip => clip.Name == UiLanguage.Get("VideoFootageA"));
            Assert.Equal(preview.Document.Sequence.Tracks.Select(track => track.Id),
                file.Document.Sequence.Tracks.Select(track => track.Id));
            using var pipeline = await FramePipeline.LoadAsync(file, TestContext.Current.CancellationToken);
            Assert.Equal(10, pipeline.Duration, 3);
            Assert.False(pipeline.Mix.HasAudio);
        }
        finally
        {
            dialog.Close();
        }
    }

    [AvaloniaFact]
    public async Task ExplicitMusicPresetOpensItsGroupAndCreatesAVisualOnlyTimeline()
    {
        var host = Host();
        var preset = new LibraryCatalog(host.DirectoryPath).ListTemplates()
            .Single(entry => entry.Name == UiLanguage.Get("NodeBackdropAurora"));
        var draft = new NewProjectViewModel(host, ProjectDocument.CreateDefault("Blank"), null, false, preset);
        var dialog = new NewProjectDialog(draft);
        try
        {
            dialog.Show();
            Render(dialog);
            Assert.True(dialog.Section(MUSIC).IsExpanded);
            Assert.False(dialog.Section(VIDEO).IsExpanded);
            Assert.Equal(preset, draft.Selected!.Template);
            Assert.Same(draft.Selected, dialog.ChoiceList(MUSIC).SelectedItem);
            Assert.NotNull(dialog.ChoiceList(MUSIC).ContainerFromItem(draft.Selected));
            Assert.Null(dialog.Templates.SelectedItem);
            Assert.False(dialog.FormatEditor.IsVisible);
            Assert.Null(dialog.FindControl<Control>("AudioEditor"));
            await WaitForThumbnailAsync(dialog, draft);
            Render(dialog, "music-template");
            var created = await draft.CreateAsync();
            Assert.NotNull(created);
            var file = ProjectStore.Open(created.Path);
            Assert.Empty(file.Document.Assets);
            var effect = Assert.Single(Assert.Single(file.Document.Sequence.Tracks).Clips);
            Assert.Equal(ClipKind.Effect, effect.Kind);
            using var pipeline = await FramePipeline.LoadAsync(file, TestContext.Current.CancellationToken);
            Assert.Equal(effect.Duration, pipeline.Duration, 3);
            Assert.False(pipeline.Mix.HasAudio);
        }
        finally
        {
            dialog.Close();
        }
    }

    [AvaloniaFact]
    public async Task PersonalTemplatePathsMergeWithBuiltinsAndRevealOnlyTheSelectedBranch()
    {
        const string TITLES = VIDEO + "/片头";
        const string WINTER = TITLES + "/冬季";
        const string HINT = "替换镜头 A，再修改片头标题。";
        var host = Host();
        var catalog = new LibraryCatalog(host.DirectoryPath);
        var snow = catalog.ListTemplates().Single(entry => entry.BuiltIn &&
            Path.GetFileName(entry.Path) == "Builtin.VideoSnow.nvproj");
        var source = catalog.CreateProject(snow, directory.FullName, "原始工程");
        Install("开场", TITLES);
        Install("冬日", new JsonArray(VIDEO, "片头", "冬季"), HINT);
        Install("独立片头", new JsonArray("个人收藏", "片头"));
        var installed = catalog.ListTemplates().Where(entry => !entry.BuiltIn).ToArray();
        Assert.Equal(3, installed.Length);
        Assert.Equal(TITLES, Assert.Single(installed, entry => entry.Name == "开场").TemplateCategory);
        var preset = Assert.Single(installed, entry => entry.Name == "冬日");
        Assert.Equal(WINTER, preset.TemplateCategory);
        var draft = new NewProjectViewModel(host, source.Document, null, false, preset);
        var dialog = new NewProjectDialog(draft);
        try
        {
            dialog.Show();
            Render(dialog, "template-categories");
            Assert.Equal(6, dialog.Sections.Count);
            Assert.Equal(2, dialog.Templates.ItemCount);
            Assert.True(dialog.Section(VIDEO).IsExpanded);
            Assert.True(dialog.Section(TITLES).IsExpanded);
            Assert.True(dialog.Section(WINTER).IsExpanded);
            Assert.False(dialog.Section(MUSIC).IsExpanded);
            Assert.False(dialog.Section("个人收藏").IsExpanded);
            Assert.False(dialog.Section("个人收藏/片头").IsExpanded);
            Assert.Equal("片头", dialog.Section(TITLES).Title);
            Assert.Equal("冬季", dialog.Section(WINTER).Title);
            Assert.Equal("个人收藏", dialog.Section("个人收藏").Title);
            Assert.Equal(4, dialog.ChoiceList(VIDEO).ItemCount);
            Assert.Equal("开场", Assert.Single(dialog.ChoiceList(TITLES).Items.OfType<ProjectChoice>()).Name);
            var winter = dialog.ChoiceList(WINTER);
            Assert.True(winter.IsEffectivelyVisible);
            Assert.Same(draft.Selected, winter.SelectedItem);
            Assert.Equal(preset, draft.Selected!.Template);
            Assert.Equal(HINT, draft.TemplateHint);
            Assert.Null(dialog.ChoiceList(TITLES).SelectedItem);
            Assert.Null(dialog.ChoiceList(VIDEO).SelectedItem);
            var created = await draft.CreateAsync();
            Assert.NotNull(created);
            Assert.Equal("冬日", created.Document.Name);
            Assert.NotEmpty(created.Document.Sequence.Tracks);
            Assert.Equal(source.Document.Sequence.Tracks.Length, created.Document.Sequence.Tracks.Length);
            Assert.Null(draft.PreviewSource);
            Assert.Null(dialog.Thumbnail.Source);
            var manifest = JsonNode.Parse(File.ReadAllText(created.Path))!.AsObject();
            Assert.False(manifest.ContainsKey("TemplateCategory"));
            Assert.False(manifest.ContainsKey("TemplateHint"));
            var alternative = draft.Choices.Single(choice => choice.Name == "独立片头");
            dialog.Height = dialog.MinHeight;
            Render(dialog);
            draft.Selected = alternative;
            Render(dialog);
            Assert.Equal("VideoReplaceHint", draft.TemplateHint);
            Assert.True(dialog.Section("个人收藏").IsExpanded);
            Assert.True(dialog.Section("个人收藏/片头").IsExpanded);
            var favorites = dialog.ChoiceList("个人收藏/片头");
            Assert.Same(alternative, favorites.SelectedItem);
            var row = Assert.IsType<ListBoxItem>(favorites.ContainerFromItem(alternative));
            var offset = row.TranslatePoint(default, dialog.TemplateRegion);
            Assert.NotNull(offset);
            Assert.InRange(offset.Value.Y, 0, dialog.TemplateRegion.Bounds.Height - row.Bounds.Height);
            Assert.Null(winter.SelectedItem);
            Assert.Null(dialog.ChoiceList(TITLES).SelectedItem);
        }
        finally
        {
            dialog.Close();
        }

        void Install(string name, JsonNode category, string hint = "VideoReplaceHint")
        {
            var entry = catalog.SaveTemplate(name, source);
            var definition = JsonNode.Parse(File.ReadAllText(entry.Path))!.AsObject();
            definition["TemplateCategory"] = category;
            definition["TemplateHint"] = hint;
            File.WriteAllText(entry.Path, definition.ToJsonString());
        }
    }

    [AvaloniaFact]
    public async Task ScrolledPersonalTemplateKeepsItsOwnAudioAndClipTiming()
    {
        var host = Host();
        var catalog = new LibraryCatalog(host.DirectoryPath);
        var project = CreateWithAudio(ProjectDocument.CreateDefault("工程模板"));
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
            Assert.False(dialog.Section(VIDEO).IsExpanded);
            Assert.False(dialog.Section(MUSIC).IsExpanded);
            Assert.False(dialog.FormatEditor.IsVisible);
            Assert.Null(dialog.FindControl<TextBox>("AudioPath"));
            Render(dialog, "templates");
            Assert.True(dialog.Submit.IsEnabled);
            Click(dialog, dialog.Submit);
            var file = await result.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.NotNull(file);
            var audio = Assert.Single(file.Document.Assets);
            Assert.Equal(Assert.Single(project.Document.Assets).Id, audio.Id);
            Assert.StartsWith("Assets/", audio.Path);
            var clip = Assert.Single(Assert.Single(file.Document.Sequence.Tracks).Clips);
            Assert.Equal(audio.Id, clip.AssetId);
            Assert.Equal(Assert.Single(Assert.Single(project.Document.Sequence.Tracks).Clips).Id, clip.Id);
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
            dialog.Templates.SelectedItem = voyage;
            Render(dialog, "voyage");
            Assert.True(dialog.PreviewBox.IsVisible);
            Assert.NotNull(dialog.Thumbnail.Source);
            Assert.False(dialog.Section(VIDEO).IsExpanded);
            Assert.False(dialog.Section(MUSIC).IsExpanded);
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
            Assert.True(dialog.FormatEditor.IsVisible);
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
            Assert.Empty(dialog.Sections);
            Assert.Null(dialog.FindControl<Control>("AudioEditor"));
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
        var file = CreateWithAudio(project);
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
            Assert.Single(Directory.GetFiles(Path.Combine(file.DirectoryPath, "Caches", "Spectrum"), "*.spectrum"));
            stages.Clear();
            await OpenAsync();
            Assert.Contains(stages, item => item.Stage == "CheckingSpectrum");
            Assert.DoesNotContain(stages, item => item.Stage == "DecodingStereo");
            // Timeline audio tiles may still be loading when the preview is ready.
            var history = host.Tasks.GetSnapshots().Where(task => task.IsFinished).ToArray();
            Assert.Equal(2, history.Length);
            Assert.All(history, task =>
            {
                Assert.Equal("Tasks.Preview", task.Name);
                Assert.Equal(StudioTaskState.Succeeded, task.State);
            });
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

    private static async Task<ProjectFile> WaitForThumbnailAsync(NewProjectDialog dialog, NewProjectViewModel draft)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (dialog.Thumbnail.Source is null && !draft.HasError)
        {
            await Task.Delay(20, timeout.Token);
        }
        Assert.False(draft.HasError, draft.Error);
        var preview = draft.PreviewSource;
        Assert.NotNull(preview);
        var selected = draft.Selected!.Template!;
        Assert.Equal(selected.Path, preview.Path);
        Assert.Equal(UiLanguage.Format("TemplatePreviewTime", selected.PreviewSeconds), draft.PreviewCaption);
        Assert.Equal(UiLanguage.Format("TemplatePreviewTip", selected.PreviewSeconds), draft.PreviewTip);
        Assert.True(dialog.PreviewBox.IsVisible);
        Assert.NotNull(dialog.Thumbnail.Source);
        return preview;
    }

    private ProjectFile CreateWithAudio(ProjectDocument document)
    {
        var path = Path.Combine(directory.FullName, "静音.wav");
        SourceTestAudio.Write(path, AudioMix.SAMPLE_RATE / 10, _ => (0, 0));
        return SourceTestAudio.CreateProject(directory.FullName, document, path, .1);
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
