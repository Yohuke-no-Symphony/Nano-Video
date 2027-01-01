using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class DataAssetUiTests
{
    [AvaloniaFact]
    public async Task ScoreInspectorEditsAndRestoresTheSameFileAndId()
    {
        await using var app = new McpStudioFixture();
        var studio = app.Studio;
        app.Host.Configure(app.Host.Settings with { AutoRefreshAssets = false });
        studio.Window.ShowPanel(WorkbenchPanel.Properties);
        var inspector = Tool<ScrollViewer>(studio, WorkbenchPanel.Properties);
        var id = studio.CreateDataAsset("Score", DataAssetDocument.From(
            new EventScoreAsset { TrackNames = ["One"] }, EventScoreAsset.TYPE_ID, "Image"));
        Render(studio);
        var tree = Tool<AssetTreeView>(studio, WorkbenchPanel.Assets);
        Assert.Equal("Image", tree.Model.Find(id)!.Icon);
        var file = AssetCatalog.Resolve(studio.File!, studio.Document.Assets.Single(asset => asset.Id == id));
        EventScoreAsset Read() => DataAssetDocument.Parse(File.ReadAllText(file))!.Read<EventScoreAsset>();
        Assert.Empty(Read().Notes);
        Assert.True(File.Exists(file + ".meta"));
        Find<Button>(inspector, "DataAssetAddNote").Command!.Execute(null);
        Render(studio);
        Assert.Equal(60, Assert.Single(Read().Notes).Pitch);
        Assert.Equal(1, Find<ListBox>(inspector, "DataAssetNotes").ItemCount);
        Find<Button>(inspector, "DataAssetRemoveNote").Command!.Execute(null);
        Render(studio);
        Assert.Empty(Read().Notes);
        await History(studio, "UndoProject");
        Assert.Single(Read().Notes);
        await History(studio, "RedoProject");
        Assert.Empty(Read().Notes);
        Assert.Equal(id, studio.Document.Assets.Single(asset => asset.Path.EndsWith(".nvasset")).Id);
        Assert.Equal("Image", tree.Model.Find(id)!.Icon);
    }

    [AvaloniaFact]
    public async Task ProjectMenusAndInspectorUseTheSameScriptSchemaAndStableFieldKeys()
    {
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Options", """
            using NanoVideo.Core.Assets;
            using NanoVideo.Scripting;

            [CreateAssetMenu("Lab/Options", Id = "example.options", Icon = "Note")]
            public sealed class Options : DataAsset
            {
                [Input("visible", "Show", true)] public bool Show { get; set; }
                [Input("labels", "Labels")] public string[] Labels { get; set; } = [];
            }
            """, []) { Path = "Assets/Options.cs" };
        var editor = new ScriptAsset(Guid.NewGuid(), "Code", "Menus", """
            using NanoVideo.Scripting;

            public static class Menus
            {
                [MenuItem("Lab/Inspect", Shortcut = "Primary+Shift+F10")]
                [MenuItem("CONTEXT/Options/Inspect")]
                [MenuItem("Assets/Inspect")]
                [MenuItem("Assets/Create/Duplicate")]
                private static void Inspect(MenuCommand command) { }
            }
            """, []) { Path = "Assets/Editor/Menus.cs" };
        await using var app = new McpStudioFixture(new ProjectDocument("Menu", 160, 90, new(30))
        {
            Scripts = [script, editor]
        }, trustFixture: true);
        var studio = app.Studio;
        app.Host.Configure(app.Host.Settings with { AutoRefreshAssets = false });
        studio.Window.ShowPanel(WorkbenchPanel.Properties);
        var inspector = Tool<ScrollViewer>(studio, WorkbenchPanel.Properties);
        var tree = Tool<AssetTreeView>(studio, WorkbenchPanel.Assets);
        Render(studio);
        var menu = studio.Window.FindControl<Menu>("MenuBar")!;
        var lab = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Lab"));
        Assert.Equal(Key.F10, Assert.Single(lab.Items.OfType<MenuItem>()).InputGesture!.Key);
        var context = new ContextMenu();
        tree.AppendScriptMenus!(context, null);
        Assert.Contains(context.Items.OfType<MenuItem>(), item => Equals(item.Tag, "Assets/Inspect"));
        Assert.Equal("Assets/Create/Duplicate", Assert.Single(tree.ScriptCreationItems!()).Tag);
        var options = tree.DataCreationItems!().Single(item => Equals(item.Header, "Lab"));
        Assert.Single(options.Items.OfType<MenuItem>()).Command!.Execute(null);
        Render(studio);
        ProjectResource Resource() => studio.Document.Resources.Single(item => item.Extension == ".nvasset");
        var resource = Resource();
        Assert.Equal("example.options", DataAssetDocument.Parse(resource.Source)!.TypeId);
        var actions = inspector.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "InspectorMenu");
        Assert.Contains(Assert.IsType<MenuFlyout>(actions.Flyout).Items.OfType<MenuItem>(),
            item => Equals(item.Tag, "CONTEXT/Options/Inspect"));
        var toggle = Find<CheckBox>(inspector, "ComponentInput-visible");
        Assert.True(toggle.IsChecked);
        toggle.IsChecked = false;
        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Render(studio);
        Assert.False(DataAssetDocument.Parse(Resource().Source)!.Data.GetProperty("visible").GetBoolean());
        await History(studio, "UndoProject");
        Assert.True(DataAssetDocument.Parse(Resource().Source)!.Data.GetProperty("visible").GetBoolean());
        Assert.Equal(resource.Id, Resource().Id);
    }

    [AvaloniaFact]
    public async Task BrokenEditorKeepsTheMenuUntilAReplacementBuildSucceedsOrTheSourceIsRemoved()
    {
        var token = TestContext.Current.CancellationToken;
        var editor = new ScriptAsset(Guid.NewGuid(), "Code", "Menus", """
            using NanoVideo.Scripting;
            public static class Commands
            {
                [MenuItem("Custom/Before")]
                public static void Run() { }
            }
            """, []) { Path = "Assets/Editor/Menus.cs" };
        await using var app = new McpStudioFixture(new ProjectDocument("Commands", 160, 90, new(30))
        {
            Scripts = [editor]
        }, trustFixture: true);
        app.Host.Configure(app.Host.Settings with { AutoRefreshAssets = false });
        var studio = app.Studio;
        var menu = studio.Window.FindControl<Menu>("MenuBar")!;
        MenuItem? Custom() => menu.Items.OfType<MenuItem>().SingleOrDefault(item => Equals(item.Header, "Custom"));
        MenuItem Entry() => Assert.Single(Custom()!.Items.OfType<MenuItem>());
        async Task Refresh(ScriptAsset[] scripts)
        {
            studio.Edit(studio.Document with { Scripts = scripts });
            await app.Host.Tasks.DrainAsync(token);
            Render(studio);
        }
        var before = Entry();
        await Refresh([editor with { Source = editor.Source + "!" }]);
        Assert.Same(before, Entry());
        await Refresh([editor with { Source = editor.Source.Replace("Before", "After") }]);
        Assert.Equal("After", Entry().Header);
        Assert.False(before.Command!.CanExecute(null));
        await Refresh([]);
        Assert.Null(Custom());
    }

    [AvaloniaFact]
    public async Task GeneratedNotesRemainReadableAndProjectMenuExtractsIndependentDataAndMedia()
    {
        var root = Directory.CreateTempSubdirectory("nv-score-extract-");
        try
        {
            var file = ProjectCreationService.Create(root.FullName, new("Generated", 160, 90, new(30)));
            var folder = Path.Combine(file.DirectoryPath, "Assets");
            Directory.CreateDirectory(Path.Combine(folder, "Editor"));
            await File.WriteAllTextAsync(Path.Combine(folder, "Editor", "SequenceImporter.cs"), """
                using NanoVideo.Core.Assets;
                using NanoVideo.Scripting;
                [ScriptedImporter(1, "sequence")]
                public sealed class SequenceImporter : ScriptedImporter
                {
                    [Input("name", "Name", "Excerpt")] public string Name { get; set; } = "";
                    public override void OnImportAsset(AssetImportContext context)
                    {
                        context.AddObjectToAsset("notes", new EventScoreAsset
                        {
                            TrackNames = [Name], DurationSeconds = 1,
                            Notes = [new(0, .2, 0, 60, 1), new(.5, 1, 0, 72, .5f)]
                        }, Name, "Assets/Chip.png");
                        context.AddMedia("sprite", "png", context.Source.ToArray(), "Sprite");
                        context.SetMainObject("notes");
                    }
                }
                """, TestContext.Current.CancellationToken);
            using (var chip = new SKBitmap(16, 16))
            {
                chip.Erase(new(26, 174, 128));
                using var png = chip.Encode(SKEncodedImageFormat.Png, 100);
                await File.WriteAllBytesAsync(Path.Combine(folder, "Chip.png"), png.ToArray(), TestContext.Current.CancellationToken);
            }
            var input = Path.Combine(folder, "song.sequence");
            var image = await File.ReadAllBytesAsync(Path.Combine(folder, "Chip.png"), TestContext.Current.CancellationToken);
            await File.WriteAllBytesAsync(input, image, TestContext.Current.CancellationToken);
            await using var app = new McpStudioFixture(existing: AssetDatabase.Refresh(file), trustFixture: true);
            app.Host.Configure(app.Host.Settings with { AutoRefreshAssets = false });
            var studio = app.Studio;
            studio.Window.ShowPanel(WorkbenchPanel.Properties);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(30));
            while (!studio.Document.Assets.Any(item => item.Origin is not null))
            {
                await Task.Delay(30, deadline.Token);
            }
            var source = studio.Document.Resources.Single(item => item.Extension == ".sequence");
            var generated = Assert.Single(studio.Document.Assets, asset => asset.Origin?.Key == "notes");
            var sprite = Assert.Single(studio.Document.Assets, asset => asset.Origin?.Key == "sprite");
            var original = AssetCatalog.Resolve(studio.File!, generated);
            var bytes = await File.ReadAllBytesAsync(original, deadline.Token);
            var tree = Tool<AssetTreeView>(studio, WorkbenchPanel.Assets);
            var inspector = Tool<ScrollViewer>(studio, WorkbenchPanel.Properties);
            IEnumerable<MenuItem> Extraction() => tree.CreateContextMenu().Items.OfType<MenuItem>()
                .Where(item => Equals(item.Header, UiLanguage.Get("DataAsset.Extract")));
            tree.SelectResource(source.Id);
            Render(studio);
            Assert.Empty(Extraction());
            var field = Find<Grid>(inspector, "ComponentInput-name");
            Assert.Equal("Excerpt", Assert.Single(field.GetVisualDescendants().OfType<TextBox>()).Text);
            tree.SelectResource(generated.Id);
            Render(studio);
            var notes = Find<ListBox>(inspector, "DataAssetNotes");
            Assert.True(notes.IsEffectivelyEnabled);
            notes.SelectedIndex = 1;
            Assert.False(Find<Button>(inspector, "DataAssetAddNote").IsEffectivelyEnabled);
            Assert.DoesNotContain(inspector.GetVisualDescendants().OfType<Button>(),
                button => AutomationProperties.GetAutomationId(button) == "DataAssetExtract");
            var extract = Assert.Single(Extraction());
            extract.Command!.Execute(null);
            Render(studio);
            Assert.Empty(Extraction());
            extract.Command!.Execute(null);
            var copy = studio.Document.Assets.Single(item => item.Origin is null && item.Kind == AssetKind.Midi);
            Assert.EndsWith("Excerpt.nvasset", copy.Path);
            Assert.Equal("Assets/Chip.png", copy.Icon);
            Assert.StartsWith("image:", tree.Model.Find(copy.Id)!.Icon);
            Assert.NotEqual(generated.Id, copy.Id);
            var add = Find<Button>(inspector, "DataAssetAddNote");
            Assert.True(add.IsEffectivelyEnabled);
            add.Command!.Execute(null);
            Render(studio);
            Assert.Equal(3, Find<ListBox>(inspector, "DataAssetNotes").ItemCount);
            Assert.StartsWith("image:", tree.Model.Find(copy.Id)!.Icon);
            Assert.Equal(bytes, await File.ReadAllBytesAsync(original, deadline.Token));
            tree.SelectResource(sprite.Id);
            Render(studio);
            Assert.True(tree.Model.Find(sprite.Id)!.ReadOnly);
            var spriteSource = AssetCatalog.Resolve(studio.File!, sprite);
            Assert.Single(Extraction()).Command!.Execute(null);
            await app.Host.Tasks.DrainAsync(deadline.Token);
            Render(studio);
            var clone = Assert.Single(studio.Document.Assets, asset => asset.Origin is null && asset.Name == "Sprite.png");
            Assert.NotEqual(sprite.Id, clone.Id);
            var path = AssetCatalog.Resolve(studio.File!, clone);
            Assert.Equal(image, await File.ReadAllBytesAsync(path, deadline.Token));
            await History(studio, "UndoProject");
            Assert.DoesNotContain(studio.Document.Assets, asset => asset.Id == clone.Id);
            Assert.Contains(studio.Document.Assets, asset => asset.Id == sprite.Id);
            Assert.Equal(image, await File.ReadAllBytesAsync(spriteSource, deadline.Token));
            Assert.Equal(image, await File.ReadAllBytesAsync(input, deadline.Token));
        }
        finally
        {
            root.Delete(true);
        }
    }

    private static async Task History(StudioController studio, string id)
    {
        var command = studio.Window.Commands.Single(item => item.Id == id);
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(command.Command).ExecuteAsync(null);
        Render(studio);
    }

    private static T Find<T>(Control panel, string id) where T : Control =>
        panel.GetVisualDescendants().OfType<T>().Single(item => AutomationProperties.GetAutomationId(item) == id);

    private static T Tool<T>(StudioController studio, WorkbenchPanel panel) where T : Control =>
        Assert.IsType<T>(studio.Window.Workbench.Tools.Single(tool => tool.Panel == panel).Body.Content);

    private static void Render(StudioController studio)
    {
        Dispatcher.UIThread.RunJobs();
        studio.Window.UpdateLayout();
    }
}
