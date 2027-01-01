using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Editors;
using NanoVideo.Desktop.Extensions;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Pipeline;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed partial class EditorWindowTests
{
    private const string SOURCE = """
        using NanoVideo.Scripting;
        using NanoVideo.Core.Scripting;
        [EditorWindowMenu("Lab/Counter", View = "Tool.axaml")]
        public sealed class Counter : EditorWindow
        {
            private int count;
            public override string SaveState() => count.ToString();
            public override void RestoreState(string state) => count = int.Parse(state);
            public override void CreateGUI(EditorWindowContext ui)
            {
                if (ui.Button("increment", "+"))
                {
                    count++;
                }
                ui.Label("heading", "Sample " + count);
                var canvas = ui.Canvas("pad", 80);
                canvas.Rect(0, 0, 1000, 80, 0xffcc9933);
                if (canvas.Event.Kind == "up")
                {
                    var clip = ui.Snapshot.Clips[0];
                    ui.Apply(new EditorChangeSet(ui.Snapshot.Revision, ui.Snapshot.TimelineId)
                    {
                        TextChanges = [new(clip.Id, "Choice " + count)]
                    });
                }
            }
        }
        """;
    private const string VIEW = """
        <UserControl xmlns="https://github.com/avaloniaui"
                     xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" xmlns:nv="using:NanoVideo">
          <UserControl.Styles><StyleInclude Source="Tool.Styles.axaml"/></UserControl.Styles>
          <StackPanel>
            <TextBlock x:Name="heading" Foreground="{DynamicResource WorkbenchText}"/>
            <Button x:Name="increment" Classes="local"/>
            <nv:Canvas x:Name="pad"/>
          </StackPanel>
        </UserControl>
        """;
    private const string STYLE = """
        <Styles xmlns="https://github.com/avaloniaui">
          <Style Selector="Button.local"><Setter Property="MinWidth" Value="113"/></Style>
          <Style Selector="Button.local:pointerover"><Setter Property="Opacity" Value="0.9"/></Style>
        </Styles>
        """;

    private static ProjectDocument Project()
    {
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Tool", SOURCE, []) { Path = "Assets/Editor/Tool.cs" };
        var layer = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 2) { Text = new("A") };
        return new("Editor", 160, 90, new(30))
        {
            Scripts = [script], Resources = [new(Guid.NewGuid(), "Assets/Editor/Tool.axaml", VIEW),
                new(Guid.NewGuid(), "Assets/Editor/Tool.Styles.axaml", STYLE)],
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [layer] }] }
        };
    }

    [AvaloniaFact]
    public void DynamicTabsRetainTheSameControlAndCanVetoClose()
    {
        var owner = App.CreateMainWindow();
        owner.Show();
        try
        {
            var workbench = owner.Workbench;
            var closed = 0;
            var accept = false;
            var tool = workbench.OpenEditor("sample", "Sample", () => new TextBox(), () => accept, () => closed++);
            Assert.Same(tool, workbench.OpenEditor("sample", "Sample", () => throw new InvalidOperationException()));
            workbench.FloatEditor("sample");
            var preview = workbench.Tools.Single(item => item.Panel == WorkbenchPanel.Preview);
            Assert.Same(preview, Assert.IsAssignableFrom<Dock.Model.Core.IDock>(preview.Owner).ActiveDockable);
            workbench.OpenEditor("other", "Other", () => new TextBox());
            Dispatcher.UIThread.RunJobs();
            var layout = workbench.Capture();
            Assert.True(layout.IsValid());
            Assert.Contains(layout.Floating, window => window.Content.EditorIds.Contains("sample"));
            workbench.Apply(WorkbenchLayout.Programming);
            workbench.Apply(layout);
            Assert.Same(tool, workbench.Editors["sample"].Body.Content);
            workbench.DockEditor("sample");
            Assert.False(workbench.CloseEditor("sample"));
            accept = true;
            Assert.True(workbench.CloseEditor("sample"));
            Assert.Equal(1, closed);
            workbench.Apply(layout);
            Assert.DoesNotContain("sample", workbench.Capture().EditorIds);
            Assert.True(workbench.IsVisible(WorkbenchPanel.Preview));
            Assert.Single(workbench.Editors);
        }
        finally
        {
            owner.Close();
        }
    }

    [AvaloniaFact]
    public void TemplatesRejectCodeMissingBindingsCyclesAndExternalResources()
    {
        var resources = Project().Resources;
        var view = new EditorTemplate(resources);
        _ = view.Load("Assets/Editor/Tool.cs", "Tool.axaml");
        var mismatch = Assert.Throws<InvalidDataException>(() => view.Validate(_ => false, (_, _) => false));
        Assert.Contains("Tool.axaml (", mismatch.Message);
        Assert.Contains("heading", mismatch.Message);
        foreach (var invalid in new[]
        {
            VIEW.Replace("<UserControl ", "<UserControl x:Class=\"Application\" "),
            VIEW.Replace("Tool.Styles.axaml", "../../Outside.axaml"),
            VIEW.Replace("Tool.Styles.axaml", "file:///tmp/Evil.axaml"),
            "<Include Source=\"Tool.axaml\"/>",
            "<Button Click=\"Execute\"/>",
            "<!DOCTYPE view [<!ENTITY value 'no'>]><Button Content=\"&value;\"/>"
        })
        {
            var bad = new EditorTemplate([resources[0] with { Source = invalid }, resources[1]]);
            Assert.Throws<InvalidDataException>(() => bad.Load("Assets/Editor/Tool.cs", "Tool.axaml"));
        }
    }

    [Fact]
    public void AssetReferencesAndScriptBuildsRespectTheEditorBoundary()
    {
        var document = Project();
        var script = document.Scripts.Single();
        var template = document.Resources[0];
        var styles = document.Resources[1];
        Assert.Contains(template.Id, ResourceReferences.Dependencies(document, script.Id));
        Assert.Contains(styles.Id, ResourceReferences.Dependencies(document, template.Id));
        var moved = EditorViews.Relocate(document, document with
        {
            Resources = [template with { Path = "Assets/UI/Panel.axaml" }, styles]
        });
        Assert.Contains("../UI/Panel.axaml", moved.Scripts.Single().Source);
        Assert.Contains("../Editor/Tool.Styles.axaml", moved.Resources[0].Source);
        Assert.Empty(ScriptSources.Enumerate(document));
        var version = ScriptVersion.Compile([script with { Source = SOURCE + "\n!" }], TestContext.Current.CancellationToken);
        Assert.True(version.Success);
        Assert.False(version.EditorBuild.Success);
        Assert.False(version.Blocks(document));
        Assert.Empty(version.Build.Scripts);
        var broken = script with { Id = Guid.NewGuid(), Source = "class Broken {", Path = "Assets/Editor/Broken.cs" };
        var isolated = ScriptVersion.Compile([script, broken], TestContext.Current.CancellationToken);
        Assert.False(isolated.EditorBuild.Success);
        Assert.True(isolated.BuildForWindow("Counter").Success);
        Assert.Equal("Counter", Assert.Single(isolated.AvailableEditors.Windows).Key);
        var runtime = new ScriptAsset(Guid.NewGuid(), "Code", "Runtime", "class R { Counter value; }", [])
        {
            Path = "Assets/Runtime.cs"
        };
        Assert.False(ScriptVersion.Compile([script, runtime], TestContext.Current.CancellationToken).Build.Success);
    }

    [AvaloniaFact]
    public async Task FocusReloadFailureRecoveryAndSingleHistoryRoundTrip()
    {
        await using var app = new McpStudioFixture(Project(), trustFixture: true);
        var studio = app.Studio;
        var window = studio.Window;
        await studio.OpenScriptWindowAsync("Counter");
        var pair = Assert.Single(studio.ScriptWindows);
        var session = pair.Value;
        await WaitFor(() => session.Content?.GetVisualDescendants().OfType<Button>()
            .Any(button => button.Name == "increment") == true || session.HasError);
        Assert.Null(session.Error);
        T Find<T>(string name) where T : Control => session.Content!.GetLogicalDescendants().OfType<T>().Single(item => item.Name == name);
        Assert.Equal(113, Find<Button>("increment").MinWidth);
        Assert.Equal("Sample 0", Find<TextBlock>("heading").Text);
        Find<Button>("increment").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitFor(() => Find<TextBlock>("heading").Text == "Sample 1");
        await studio.OpenScriptWindowAsync("Counter");
        Assert.Same(session, Assert.Single(studio.ScriptWindows).Value);
        await studio.OpenScriptWindowAsync("Counter", create: true);
        var second = studio.ScriptWindows.Single(item => item.Key != pair.Key);
        await WaitFor(() => second.Value.DrawCount > 0);
        Assert.Equal("Sample 0", second.Value.Content!.GetLogicalDescendants().OfType<TextBlock>().Single(item => item.Name == "heading").Text);
        Assert.True(window.Workbench.CloseEditor(second.Key));
        Assert.True(second.Value.IsDisposed);
        // A queued gesture cannot commit to a later revision, even before its worker invocation starts.
        session.Post(new("up", "pad"));
        var previous = session.Content;
        var resources = studio.Document.Resources;
        studio.Edit(studio.Document with { Resources = [resources[0], resources[1] with { Source = "<bad/>" }] });
        await WaitFor(() => session.HasError);
        Assert.Same(previous, session.Content);
        Assert.Equal("A", Current());
        studio.Edit(studio.Document with { Resources = resources });
        await WaitFor(() => !session.HasError && session.Content != previous);
        Assert.Equal("Sample 1", Find<TextBlock>("heading").Text);
        var version = studio.Document.Scripts[0];
        studio.Edit(studio.Document with { Scripts = [version with { Source = SOURCE + "!" }] });
        await WaitFor(() => session.HasError);
        studio.Edit(studio.Document with { Scripts = [version with { Source = SOURCE.Replace("Sample ", "Changed ") }] });
        await WaitFor(() => !session.HasError && Find<TextBlock>("heading").Text == "Changed 1");
        session.Post(new("up", "pad"));
        string? Current() => studio.Document.Sequence.Tracks.Single().Clips.Single().Text!.Content;
        await WaitFor(() => Current() == "Choice 1");
        var checkpoint = studio.HistoryCheckpoint(studio.Document.TimelineId, true)!;
        await app.InvokeAsync("undo", new { scope = app.Scope, expectedEditId = checkpoint.Id });
        Assert.Equal("A", Current());
        await app.InvokeAsync("redo", new { scope = app.Scope, expectedEditId = checkpoint.Id });
        Assert.Equal("Choice 1", Current());
        Assert.True(window.Workbench.CloseEditor(pair.Key));
        Assert.True(session.IsDisposed);
        await studio.OpenScriptWindowAsync("Counter");
        var active = Assert.Single(studio.ScriptWindows).Value;
        await WaitFor(() => active.DrawCount > 0);
        active.Post(new("up", "pad"));
        window.Commands.Single(command => command.Id == "Revoke").Command.Execute(null);
        await WaitFor(() => active.IsDisposed);
        Assert.Empty(studio.ScriptWindows);
        Assert.False(studio.OutputTrusted);

        async Task WaitFor(Func<bool> ready)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(12));
            while (!ready())
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                await Task.Delay(25, deadline.Token);
            }
        }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void AxamlExplicitFieldAndBindingAreIndependentOfNameAttributeOrder(bool namedFirst)
    {
        var button = namedFirst ? "x:Name=\"ResetButton\" Command=\"{Binding reset}\"" :
            "Command=\"{Binding reset}\" x:Name=\"ResetButton\"";
        var field = namedFirst ? "x:Name=\"Slider\" Key=\"Opacity\"" : "Key=\"Opacity\" x:Name=\"Slider\"";
        var template = new EditorTemplate([new(Guid.NewGuid(), "Assets/Editor/Layout.axaml", $"""
            <StackPanel xmlns="https://github.com/avaloniaui" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                        xmlns:nv="using:NanoVideo">
                <Button {button}/>
                <nv:PropertyField {field}/>
            </StackPanel>
            """)]);
        _ = template.Load("Assets/Editor/Tool.cs", "Layout.axaml");
        template.Validate(key => key == "Opacity", (key, control) => key == "reset" && control is Button);
        Assert.Equal("ResetButton", template.Find("reset")!.Name);
        Assert.Equal("Slider", template.Field("Opacity").Name);
    }

    [Fact]
    public void EditorViewConstantsFollowRelocationAndDoNotRewriteUnrelatedAttributes()
    {
        var document = Project();
        var script = document.Scripts.Single() with
        {
            Source = SOURCE.Replace("View = \"Tool.axaml\"", "View = Layout.Panel") + """

                public sealed class ExtraAttribute : System.Attribute { public string View { get; set; } }
                [Extra(View = "Tool.axaml")] public sealed class Unrelated {}
                """
        };
        var helper = new ScriptAsset(Guid.NewGuid(), "Code", "Layout", """
            public static class Layout { public const string Panel = "Tool" + ".axaml"; }
            """, []) { Path = "Assets/Editor/Layout.cs" };
        document = document with { Scripts = [script, helper] };
        var view = document.Resources[0];
        var renamed = EditorViews.Relocate(document, document with
        {
            Resources = [view with { Path = "Assets/Controls/Other.axaml" }, document.Resources[1]]
        });
        var movedSource = renamed.Scripts.Single(s => s.Id == script.Id).Source;
        Assert.Contains("View = \"../Controls/Other.axaml\"", movedSource);
        Assert.Contains("[Extra(View = \"Tool.axaml\")]", movedSource);
        Assert.Equal(helper.Source, renamed.Scripts.Single(s => s.Id == helper.Id).Source);
        Assert.Equal(view.Id, Assert.Single(ResourceReferences.Dependencies(renamed, script.Id)));
        var compiled = ScriptVersion.Compile(renamed.Scripts, TestContext.Current.CancellationToken);
        Assert.True(compiled.EditorBuild.Success, compiled.EditorBuild.Message);
        Assert.Equal("../Controls/Other.axaml", Assert.Single(compiled.EditorBuild.Windows).Value.View);
    }

    [Theory]
    [InlineData("\"Tool.axaml\"")]
    [InlineData("\"Tool\" + \".axaml\"")]
    public async Task ProjectOpenAndPackageKeepAxamlAndFreezingSkipsBrokenEditors(string expression)
    {
        var root = Directory.CreateTempSubdirectory("nv-template-");
        var token = TestContext.Current.CancellationToken;
        try
        {
            var project = Project();
            var code = project.Scripts.Single() with { Source = SOURCE.Replace("\"Tool.axaml\"", expression) };
            var file = ProjectStore.Open(ProjectCreationService.Create(root.FullName, project with { Scripts = [code] }).Path);
            var script = Assert.Single(file.Document.Scripts);
            Assert.Equal(2, file.Document.Resources.Count(resource => resource.Extension == ".axaml"));
            var package = Path.Combine(root.FullName, "Sample.nvpackage");
            AssetPackage.Export(file, [script.Id], package, token: token);
            var imported = AssetPackage.Open(package, token);
            Assert.True(imported.ContainsCode);
            Assert.Equal(2, imported.Manifest.Files.Count(item => item.Path.EndsWith(".axaml", StringComparison.Ordinal)));
            var destination = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Existing") with
            {
                Resources = [new(Guid.NewGuid(), "Assets/Editor/Other.axaml", "<TextBlock/>")]
            });
            var review = imported.Review(destination, token);
            using var import = review.Prepare(review.Items.ToDictionary(item => item.Id, item => item.Suggested), token);
            var copy = ProjectStore.Open(import.Commit().Path);
            var installed = Assert.Single(copy.Document.Scripts);
            Assert.True(installed.IsEditorOnly, installed.Path);
            Assert.Empty(ScriptSources.Enumerate(copy.Document));
            var tools = ScriptVersion.Compile(copy.Document.Scripts, token);
            Assert.True(tools.EditorBuild.Success, tools.EditorBuild.Message);
            var view = Assert.Single(tools.EditorBuild.Windows).Value;
            Assert.Equal("Tool.axaml", view.View);
            Assert.Single(ResourceReferences.Dependencies(copy.Document, installed.Id));
            var broken = file with { Document = file.Document with { Scripts = [script with { Source = "!" }] } };
            using var frozen = await new ProjectVersions(broken).FreezeAsync(token);
            Assert.Empty(frozen.File.Document.Scripts);
            Assert.DoesNotContain(frozen.File.Document.Resources, item => item.Extension == ".axaml");
        }
        finally
        {
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task CustomAndPinnedInspectorsComposeDefaultFieldsAndAxamlDrawers()
    {
        const string source = """
            using NanoVideo.Core.Projects;
            using NanoVideo.Scripting;
            [CustomEditor(typeof(ClipTransform), View = "Transform.axaml")]
            public sealed class Layout : IInspectorEditor
            {
                public void Build(InspectorContext ui)
                {
                    ui.Field("Opacity");
                    ui.Field("Position");
                }
            }
            [PropertyDrawer(typeof(ClipTransform), nameof(ClipTransform.Opacity), View = "Opacity.axaml")]
            public sealed class Fade : IInspectorEditor
            {
                public void Build(InspectorContext ui)
                {
                    ui.Default();
                    if (ui.Button("fade", "Fade"))
                    {
                        ui.Set(ui.Property!, .4);
                    }
                }
            }
            """;
        var project = Project();
        var script = project.Scripts.Single() with { Source = source };
        const string layout = """
            <StackPanel xmlns:nv="using:NanoVideo">
              <TextBlock Text="Coordinates"/>
              <nv:PropertyField Key="Position"/>
              <nv:PropertyField Key="Opacity"/>
            </StackPanel>
            """;
        const string drawer = """
            <StackPanel xmlns:nv="using:NanoVideo">
              <nv:PropertyField Key="Opacity"/>
              <Button Command="{Binding fade}"/>
            </StackPanel>
            """;
        await using var app = new McpStudioFixture(project with
        {
            Scripts = [script],
            Resources = [new(Guid.NewGuid(), "Assets/Editor/Transform.axaml", layout),
                new(Guid.NewGuid(), "Assets/Editor/Opacity.axaml", drawer)]
        }, trustFixture: true);
        var studio = app.Studio;
        var workbench = studio.Window.Workbench;
        var track = studio.Document.Sequence.Tracks.Single();
        var timeline = Assert.IsType<TimelinePanel>(workbench.Tools.Single(tool =>
            tool.Panel == WorkbenchPanel.Timeline).Body.Content);
        Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor.Select(new(track.Id, track.Clips.Single().Id));
        studio.Window.ShowPanel(WorkbenchPanel.Properties);
        var main = workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Properties);
        static Button? Fade(WorkbenchTool tool) => tool.Body.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(button => Equals(button.Content, "Fade"));
        await WaitFor(() => Fade(main) is not null);
        Assert.Contains(main.Body.GetVisualDescendants().OfType<TextBlock>(), label => label.Text == "Coordinates");
        main.Body.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "InspectorPin").Command!.Execute(null);
        var pin = Assert.Single(workbench.Inspectors);
        await WaitFor(() => Fade(pin) is not null);
        Assert.NotSame(Fade(main), Fade(pin));
        Fade(pin)!.Command!.Execute(null);
        await WaitFor(() => studio.Document.Sequence.Tracks.Single().Clips.Single().Transform.Opacity == .4);
        workbench.CloseInspector(pin);

        async Task WaitFor(Func<bool> ready)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(10));
            while (!ready())
            {
                Dispatcher.UIThread.RunJobs();
                studio.Window.UpdateLayout();
                await Task.Delay(25, deadline.Token);
            }
        }
    }

    [AvaloniaFact]
    public async Task ProjectDesktopToolsCompileCompiledBindingsAndRetainTheirLastSuccessfulBuild()
    {
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Palette", """
            using NanoVideo.Desktop.Extensions;
            using Avalonia.Controls;
            namespace Tools;
            public sealed class Tool : IDesktopExtension
            {
                public void Register(DesktopExtensionRegistry registry)
                {
                    registry.RegisterWindow("palette", "Tools/Palette", context => new View { DataContext = new Options() });
                }
                public void Dispose() { }
            }
            public partial class View : UserControl
            {
                public View() => InitializeComponent();
            }
            public sealed class Options
            {
                public string Title => "Verified";
            }
            """, []) { Path = "Assets/Editor/View.axaml.cs" };
        var view = new ProjectResource(Guid.NewGuid(), "Assets/Editor/View.axaml", """
            <UserControl xmlns="https://github.com/avaloniaui" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                         xmlns:local="using:Tools" x:Class="Tools.View" x:DataType="local:Options">
                <Button Name="Command" Content="{CompiledBinding Title}" />
            </UserControl>
            """);
        var initial = Project() with { Scripts = [script], Resources = [view] };
        await using var fixture = new McpStudioFixture(initial, trustFixture: true);
        var studio = fixture.Studio;
        await studio.ProjectEditorLoading.WaitAsync(TestContext.Current.CancellationToken);
        Assert.True(studio.ProjectEditorError is null, studio.ProjectEditorError);
        Assert.NotEmpty(studio.ProjectEditorAssemblies);
        var menu = studio.Window.FindControl<MenuItem>("PanelMenu")!;
        static IEnumerable<MenuItem> Menus(MenuItem parent) =>
            parent.Items.OfType<MenuItem>().SelectMany(child => Menus(child).Prepend(child));
        Menus(menu).Single(item => Equals(item.Header, "Palette")).Command!.Execute(null);
        var original = Assert.Single(studio.Window.Workbench.Editors);
        var control = Assert.IsAssignableFrom<UserControl>(original.Value.Body.Content);
        Assert.Equal("Verified", Assert.IsType<Button>(control.Content).Content);
        var old = studio.ProjectEditorAssemblies;
        studio.Edit(studio.Document with { Resources = [view with { Source = "<broken>" }] });
        await studio.ProjectEditorLoading.WaitAsync(TestContext.Current.CancellationToken);
        Assert.Same(old, studio.ProjectEditorAssemblies);
        Assert.Same(control, Assert.Single(studio.Window.Workbench.Editors).Value.Body.Content);
        studio.Edit(studio.Document with { Resources = [view with { Source = view.Source.Replace("Command", "Restored") }] });
        await studio.ProjectEditorLoading.WaitAsync(TestContext.Current.CancellationToken);
        Assert.True(studio.ProjectEditorError is null, studio.ProjectEditorError);
        Assert.NotSame(old, studio.ProjectEditorAssemblies);
        Assert.NotSame(control, Assert.Single(studio.Window.Workbench.Editors).Value.Body.Content);
        studio.Window.Commands.Single(command => command.Id == "Revoke").Command.Execute(null);
        Assert.Empty(studio.ProjectEditorAssemblies);
        Assert.Empty(studio.Window.Workbench.Editors);
    }
}
