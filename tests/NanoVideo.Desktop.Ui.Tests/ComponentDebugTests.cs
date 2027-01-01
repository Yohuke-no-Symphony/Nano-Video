using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Desktop.Playback;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ComponentDebugTests
{
    [Fact]
    public void FailedFrameKeepsOnlyItsInputsAndNavigatesToTheThrowingHelper()
    {
        var scriptId = Guid.NewGuid();
        var componentId = Guid.NewGuid();
        var inputs = new ComponentInputs(componentId, Guid.NewGuid())
        {
            Parameters = new Dictionary<string, PropertyValue> { ["gain"] = new(12) }
        };
        var error = new ScriptDiagnostic("VM1000", "bad sample", 17, 3, true)
        {
            ComponentId = componentId, ScriptId = Guid.NewGuid(), FilePath = "Assets/Shared/Helper.cs"
        };
        ScriptDiagnostic? opened = null;
        var schema = new ComponentSchema(scriptId, "Motion", "Motion", "Assets/Motion.cs",
            [new("gain", "Gain", "Number", false, "Gain"), new("value", "Position", "Number", true, "Position")]);
        var trace = new ComponentTraceViewModel(componentId, schema, issue => opened = issue);
        var complete = new ComponentFrame(1, 24);
        complete.Record(inputs, new(null, [], []) { ComponentOutputs = new() { ["value"] = new(99) } });
        trace.Show(complete, null, false, null);
        Assert.Contains("99", trace.Values);
        var failed = new ComponentFrame(2, 48);
        failed.Record(inputs, new(null, [], [error]) { WorkerProcessId = 776, Compilation = "version" });
        trace.Show(failed, null, true, null);
        Assert.Contains("PID 776", trace.Values);
        Assert.Contains("12", trace.Values);
        Assert.Contains("version", trace.Values);
        Assert.Contains(UiLanguage.Get("Console.Fallback"), trace.Values);
        Assert.DoesNotContain("99", trace.Values);
        Assert.Contains("Helper.cs (17,3)", trace.Error);
        trace.OpenSourceCommand.Execute(null);
        Assert.Same(error, opened);
        trace.Show(null, null, false, null);
        Assert.Null(trace.Error);
        Assert.Equal(UiLanguage.Get("ComponentNoFrame"), trace.Values);
    }

    [AvaloniaFact]
    public async Task RevokeWhileUsingTheLastBuildClearsTheFrameAndPreservesTheDraft()
    {
        var token = TestContext.Current.CancellationToken;
        var root = Directory.CreateTempSubdirectory("nv-component-debug-");
        var file = ComponentProbeProject.Create(root.FullName);
        var remembered = new ScriptTrust();
        remembered.Open(root.FullName, file.Path);
        remembered.Grant(true);
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false, OpenScriptsExternally = false });
        var studio = new StudioController(window, host);
        try
        {
            studio.Attach(file);
            window.Show();
            await host.Tasks.DrainAsync(token);
            var tools = window.Workbench.Tools.ToDictionary(t => t.Panel, t => t.Body.Content);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var effects = Assert.IsType<ScrollViewer>(tools[WorkbenchPanel.Properties]);
            var track = studio.Document.Sequence.Tracks.Single();
            var clip = track.Clips.Single();
            var id = clip.Components.Single().Id;
            editor.Select(new(track.Id, clip.Id));
            window.ShowPanel(WorkbenchPanel.Properties);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            while (editor.CurrentComponentFrame(id) is null)
            {
                await Task.Delay(40, timeout.Token);
            }
            Assert.Equal(24, editor.ComponentValue(id, "value")?.Scalar);
            var script = studio.Document.Scripts.Single();
            var path = Path.Combine(file.DirectoryPath, script.Path!);
            var broken = script with { Source = script.Source.Replace("Offset +", "UnknownMember +") };
            await File.WriteAllTextAsync(path, broken.Source, token);
            studio.Edit(studio.Document with { Scripts = [broken] });
            await studio.RefreshDiagnosticsAsync();
            Assert.True(studio.KeepRunningVersion);
            Assert.True(studio.TryPlaybackFile(studio.File!, out var fallback, out var status));
            Assert.Equal(UiLanguage.Get("CompileFailedFallback"), status);
            Assert.Equal(script.Source, fallback.Document.Scripts.Single().Source);
            var trace = Trace();
            Assert.Contains(UiLanguage.Get("Console.Fallback"), trace.Values);
            Assert.Contains("UnknownMember", trace.Error);
            Assert.True(File.Exists(trace.Symbols));
            var revoke = window.MenuBar.Items.OfType<MenuItem>().SelectMany(menu => menu.Items.OfType<MenuItem>())
                .Single(item => Equals(item.Header, UiLanguage.Get("Revoke")));
            await Assert.IsAssignableFrom<IAsyncRelayCommand>(revoke.Command).ExecuteAsync(null);
            Assert.False(studio.OutputTrusted);
            Assert.False(studio.KeepRunningVersion);
            Assert.False(studio.TryPlaybackFile(studio.File!, out _, out var paused));
            Assert.Equal(UiLanguage.Get("CompileFailedPaused"), paused);
            Assert.Null(editor.CurrentComponentFrame(id));
            Assert.DoesNotContain("PID", Trace().Values);
            Assert.Equal(broken.Source, studio.Document.Scripts.Single().Source);
            var reopened = ProjectStore.Open(file.Path);
            studio.Attach(reopened);
            Assert.False(studio.OutputTrusted);
            Assert.Equal(broken.Source, studio.Document.Scripts.Single().Source);
            await File.WriteAllTextAsync(path, script.Source, token);
            studio.Attach(ProjectStore.Open(file.Path));
            await host.Tasks.DrainAsync(token);
            Assert.False(studio.OutputTrusted);
            Assert.Null(studio.CompilationStatus);
            Assert.Null(editor.CurrentComponentFrame(id));

            ComponentTraceViewModel Trace()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var group = effects.GetVisualDescendants().OfType<InspectorSection>().Single(item => item.Name == "ComponentDebug");
                group.IsExpanded = true;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var view = Assert.Single(group.GetVisualDescendants().OfType<ComponentTraceView>());
                return Assert.IsType<ComponentTraceViewModel>(view.DataContext);
            }
        }
        finally
        {
            remembered.Revoke();
            studio.Attach(file);
            window.Close();
            await host.Tasks.DrainAsync(token);
            root.Delete(true);
        }
    }
}
