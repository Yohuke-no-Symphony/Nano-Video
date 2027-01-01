using System.Text.Json;
using System.Xml.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class CustomSettingsTests
{
    private const string PAGE = """
        using NanoVideo.Scripting;
        namespace Demo;

        [ProjectSettings("Demo/Subtitles/Layout", Id = "demo.layout", Keywords = new[] { "wrapping" })]
        public sealed class Layout
        {
            [Input("limit", "Column limit")] public int Limit { get; set; } = 20;
            [Input("style", "Style")] public string Style { get; set; } = "Simple";
            [Input("asset", "Script")] public NanoVideo.Core.Assets.AssetRef<NanoVideo.Core.Projects.ScriptAsset> Asset { get; set; }
        }

        [Preferences("Demo/Subtitles/Local", Id = "demo.local")]
        public sealed class Local
        {
            [Input("compact", "Compact")] public bool Compact { get; set; }
        }
        """;

    private static ScriptAsset Source(string path, string code) =>
        new(Guid.NewGuid(), "Code", Path.GetFileNameWithoutExtension(path), code, []) { Path = "Assets/" + path };

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EditorSourceSupportsPartialAndWholeCustomControlsAndKeepsLocalDataOutOfTheProject(bool explicitAssembly)
    {
        var controls = Source(explicitAssembly ? "Tools/Controls.cs" : "Editor/Controls.cs", """
            using Avalonia.Controls;
            using NanoVideo.Desktop.Extensions;
            namespace Demo;

            [SettingsEditor(typeof(Layout), "style")]
            public sealed class StyleControl : Button
            {
                public StyleControl()
                {
                    Name = "UpdateStyle";
                    Click += (_, _) => ((Layout)DataContext!).Style = "Updated";
                }
            }
            [SettingsEditor(typeof(Local))]
            public sealed class LocalControl : Button
            {
                public LocalControl()
                {
                    Name = "UpdateCompact";
                    Click += (_, _) => ((Local)DataContext!).Compact = true;
                }
            }
            """);
        var original = ProjectDocument.CreateDefault("Sample") with
        {
            Scripts = [Source("Model/Layout.cs", PAGE), controls],
            Resources = explicitAssembly ?
            [
                new(Guid.NewGuid(), "Assets/Model/Model.asmdef", """{"name":"Model"}"""),
                new(Guid.NewGuid(), "Assets/Tools/Tools.asmdef", """{"name":"Tools","enableAvalonia":true,"references":["Model"]}""")
            ] : [],
            Settings = new SettingsValues().Set("demo.layout", JsonSerializer.SerializeToElement(new { future = 12 }))
        };
        await using var fixture = new McpStudioFixture(original, trustFixture: true);
        var studio = fixture.Studio;
        await studio.ProjectEditorLoading.WaitAsync(TestContext.Current.CancellationToken);
        Assert.True(studio.ProjectEditorError is null, studio.ProjectEditorError);
        Assert.NotEmpty(studio.ProjectEditorAssemblies);
        var opening = studio.OpenPluginSettingsAsync("Demo.Layout");
        var dialog = Assert.IsType<ProjectSettingsWindow>(Assert.Single(studio.Window.OwnedWindows));
        Render(dialog);
        var branch = dialog.Categories.Items.OfType<TreeViewItem>().Single(node => Equals(node.Header, "Demo"));
        var group = Assert.IsType<TreeViewItem>(Assert.Single(branch.Items));
        Assert.Equal("Subtitles", group.Header);
        Assert.Same(Assert.Single(group.Items), dialog.Categories.SelectedItem);
        dialog.SearchBox.Text = "wrapping";
        Render(dialog);
        var result = Assert.IsType<PreferenceSearchResult>(Assert.Single(dialog.SearchResults.Items));
        Assert.Equal("Demo › Subtitles › Layout", result.Path);
        dialog.SearchBox.Text = "";
        var limit = Assert.Single(dialog.GetVisualDescendants().OfType<NumericUpDown>());
        Assert.Equal(20, limit.Value);
        limit.Value = 16;
        var picker = Assert.Single(dialog.GetVisualDescendants().OfType<AssetReferencePicker>()).Picker;
        Assert.Equal(3, picker.ItemCount);
        picker.SelectedIndex = 2;
        picker.SelectedIndex = 0;
        picker.SelectedIndex = 1;
        Assert.Equal(1, picker.SelectedIndex);
        dialog.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "UpdateStyle")
            .RaiseEvent(new(Button.ClickEvent));
        var script = studio.Document.Scripts.Single(item => item.Path == "Assets/Model/Layout.cs");
        var previous = studio.ProjectEditorAssemblies;
        File.WriteAllText(Path.Combine(studio.File!.DirectoryPath, script.Path!),
            script.Source.Replace("Demo/Subtitles/Layout", "Demo/Subtitles/Lines"));
        await studio.RefreshScriptsAsync();
        await studio.ProjectEditorLoading.WaitAsync(TestContext.Current.CancellationToken);
        Render(dialog);
        Assert.True(studio.ProjectEditorError is null, studio.ProjectEditorError);
        Assert.NotSame(previous, studio.ProjectEditorAssemblies);
        Assert.Equal("Demo/Subtitles/Lines", Assert.IsType<TabItem>(dialog.Pages.SelectedItem).Header);
        Assert.Equal(16, Assert.Single(dialog.GetVisualDescendants().OfType<NumericUpDown>()).Value);
        dialog.ApplyButton.RaiseEvent(new(Button.ClickEvent));
        Assert.False(dialog.IsVisible, ((ProjectSettingsViewModel)dialog.DataContext!).Error);
        await opening;
        var saved = studio.Document.Settings.Pages["demo.layout"];
        Assert.Equal(16, saved.GetProperty("limit").GetInt32());
        Assert.Equal(12, saved.GetProperty("future").GetInt32());
        Assert.Equal("Updated", saved.GetProperty("style").GetString());
        Assert.Contains(studio.Document.Scripts, item => item.Id == saved.GetProperty("asset").GetProperty("Id").GetGuid());

        opening = studio.OpenPluginSettingsAsync("Demo.Local");
        var preferences = Assert.IsType<PreferencesWindow>(Assert.Single(studio.Window.OwnedWindows));
        Render(preferences);
        preferences.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "UpdateCompact")
            .RaiseEvent(new(Button.ClickEvent));
        preferences.ApplyButton.RaiseEvent(new(Button.ClickEvent));
        Assert.False(preferences.IsVisible, ((PreferencesViewModel)preferences.DataContext!).Error);
        await opening;
        Assert.True(fixture.Host.Settings.PluginPreferences.Pages["demo.local"].GetProperty("compact").GetBoolean());
        Assert.False(studio.Document.Settings.Pages.ContainsKey("demo.local"));
        Assert.False(fixture.Host.Settings.PluginPreferences.Pages.ContainsKey("demo.layout"));
    }

    [AvaloniaFact]
    public async Task AProjectWithOnlyADllDiscoversSettingsAndClearsThemOnRevocation()
    {
        var root = Directory.CreateTempSubdirectory("nv-page-plugin-");
        try
        {
            var build = ProjectScripts.CompileProject([Source("Layout.cs", PAGE)],
                [new(Guid.NewGuid(), "Assets/Library.asmdef", """{"name":"DemoSettings"}""")], null, false,
                projectDirectory: root.FullName);
            Assert.True(build.Success, build.Message);
            var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Library"));
            File.WriteAllBytes(Path.Combine(file.DirectoryPath, "Assets", "DemoSettings.dll"),
                Assert.Single(build.AssemblyImages).Image.ToArray());
            file = AssetDatabase.Refresh(file);
            Assert.Empty(file.Document.Scripts);
            await using var fixture = new McpStudioFixture(existing: file, trustFixture: true);
            var studio = fixture.Studio;
            await studio.ProjectEditorLoading.WaitAsync(TestContext.Current.CancellationToken);
            Assert.True(studio.ProjectEditorError is null, studio.ProjectEditorError);
            var opening = studio.OpenPluginSettingsAsync("Demo.Layout");
            var dialog = Assert.IsType<ProjectSettingsWindow>(Assert.Single(studio.Window.OwnedWindows));
            Render(dialog);
            Assert.Contains(dialog.GetVisualDescendants().OfType<TextBox>(), box => box.Text == "Simple");
            studio.Window.Commands.Single(command => command.Id == "Revoke").Command.Execute(null);
            Render(dialog);
            Assert.DoesNotContain(dialog.Categories.Items.OfType<TreeViewItem>(), item => Equals(item.Header, "Demo"));
            dialog.CancelButton.RaiseEvent(new(Button.ClickEvent));
            await opening;
            Assert.Empty(studio.Document.Settings.Pages);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public void CommandTemplatesKeepArgumentBoundariesAndIdePreferencesFilterAuxiliaryFiles()
    {
        var root = Directory.CreateTempSubdirectory("nv-ide-settings-");
        try
        {
            var editor = Path.Combine(root.FullName, "Editor");
            File.WriteAllText(editor, "");
            var project = Path.Combine(root.FullName, "A Project.sln");
            var source = Path.Combine(root.FullName, "A {line}.cs");
            var command = ExternalEditorLauncher.Build(editor, project, source, 2, 4,
                """--title "Test Project" {project} {directory} --goto={file}:{line}:{column}""");
            Assert.Equal(["--title", "Test Project", project, root.FullName, $"--goto={source}:2:4"], command.ArgumentList);
            Assert.False(command.UseShellExecute);
            Assert.Throws<InvalidDataException>(() => ExternalEditorLauncher.Expand("\"{file}", project, source, 1, 1));
            Assert.Equal([source], ExternalEditorLauncher.Media(editor, source).ArgumentList);
            Assert.True(ExternalEditorLauncher.Media("", source).UseShellExecute);
            var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Files"));
            var assets = Path.Combine(file.DirectoryPath, "Assets");
            File.WriteAllText(Path.Combine(assets, "Data.csv"), "x,y");
            File.WriteAllText(Path.Combine(assets, "Shared.hlsli"), "");
            File.WriteAllText(Path.Combine(assets, "Sample.cs"), "public class Sample {}");
            file = AssetDatabase.Refresh(file);
            var tools = new ExternalToolsSettings { IncludeShaders = false, Extensions = ".txt, CSV" };
            ScriptWorkspace.UpdateProject(file, tools);
            var xml = XDocument.Load(ScriptWorkspace.ProjectPath(file));
            var items = xml.Descendants().Attributes("Include").Select(attribute => attribute.Value).ToArray();
            Assert.Contains("Assets/Data.csv", items);
            Assert.Contains("Assets/Sample.cs", items);
            Assert.DoesNotContain("Assets/Shared.hlsli", items);
            ScriptWorkspace.Regenerate(file, tools with { IncludeExtra = false, IncludeShaders = true });
            Assert.NotEmpty(Directory.GetFiles(file.DirectoryPath, "*.bak"));
            var updated = File.ReadAllText(ScriptWorkspace.ProjectPath(file));
            Assert.DoesNotContain("Data.csv", updated);
            Assert.Contains("Shared.hlsli", updated);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task WorkbenchDefaultsAreLocalAndAnUnrelatedApplyPreservesOtherWindowsEdits()
    {
        await using var fixture = new McpStudioFixture();
        var host = fixture.Host;
        var before = fixture.Studio.Document;
        var other = new PreferencesWindow(host);
        other.Show();
        var dialog = new PreferencesWindow(host, studio: fixture.Studio);
        dialog.Show();
        dialog.Pages.SelectedItem = dialog.WorkbenchTab;
        Render(dialog);
        dialog.TwoColumns.IsChecked = true;
        dialog.ThumbnailSize.Value = 95;
        dialog.Snap.IsChecked = true;
        dialog.EditMode.SelectedIndex = 2;
        dialog.Pages.SelectedItem = dialog.ToolsTab;
        Render(dialog);
        Assert.True(dialog.RegenerateButton.IsEnabled);
        Assert.False(other.RegenerateButton.IsEnabled);
        dialog.ExtensionsInput.Text = ".csv, .json";
        dialog.ArgumentsInput.Text = "--goto {file}:{line}:{column}";
        dialog.ApplyButton.RaiseEvent(new(Button.ClickEvent));
        Assert.False(dialog.IsVisible);
        Render(other);
        other.ApplyButton.RaiseEvent(new(Button.ClickEvent));
        Assert.True(host.WindowState.ProjectTwoColumns);
        Assert.Equal(95, host.WindowState.ProjectThumbnailSize);
        var saved = new StudioHost(host.DirectoryPath).Settings;
        Assert.True(saved.TimelineSnap);
        Assert.Equal("Overwrite", saved.TimelineEditMode);
        Assert.True(saved.ExternalTools.Handles(".csv"));
        Assert.Equal("--goto {file}:{line}:{column}", saved.ExternalTools.Arguments);
        Assert.Same(before, fixture.Studio.Document);
    }

    [AvaloniaFact]
    public async Task ReplacingANativeDependencyUsedByTheDesktopMarksItForRestart()
    {
        if ((!OperatingSystem.IsMacOS() && !OperatingSystem.IsLinux()) || !File.Exists("/usr/bin/cc"))
        {
            return;
        }
        await using var fixture = new McpStudioFixture(trustFixture: true);
        var studio = fixture.Studio;
        var project = studio.File!;
        var directory = Directory.CreateDirectory(Path.Combine(project.DirectoryPath, "Assets", "Editor")).FullName;
        var name = OperatingSystem.IsMacOS() ? "libnvcolor.dylib" : "libnvcolor.so";
        var library = Path.Combine(directory, name);
        File.WriteAllText(Path.Combine(directory, "Palette.cs"), """
            using System.Runtime.InteropServices;
            using NanoVideo.Desktop.Extensions;
            public sealed class Palette : IDesktopExtension
            {
                [DllImport("nvcolor")]
                private static extern int ReadColor();
                public void Register(DesktopExtensionRegistry registry)
                {
                    if (ReadColor() < 1)
                    {
                        throw new System.InvalidOperationException();
                    }
                }
                public void Dispose() { }
            }
            """);
        foreach (var value in new[] { 1, 2 })
        {
            var path = Path.Combine(fixture.Root, "color.c");
            File.WriteAllText(path, $"int ReadColor(void) {{ return {value}; }}");
            using var compiler = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/usr/bin/cc")
            {
                ArgumentList = { OperatingSystem.IsMacOS() ? "-dynamiclib" : "-shared", "-fPIC", path, "-o", library }
            })!;
            await compiler.WaitForExitAsync(TestContext.Current.CancellationToken);
            Assert.Equal(0, compiler.ExitCode);
            project = AssetDatabase.Refresh(project);
            studio.Attach(project);
            await studio.ProjectEditorLoading.WaitAsync(TestContext.Current.CancellationToken);
            var resource = Assert.Single(project.Document.Resources, item => item.Name == name);
            Assert.True(studio.ProjectEditorError is null, studio.ProjectEditorError);
            Assert.NotEmpty(studio.ProjectEditorAssemblies);
            Assert.Equal(value == 2, studio.IsPluginPendingRestart(resource.Id));
        }
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }
}
