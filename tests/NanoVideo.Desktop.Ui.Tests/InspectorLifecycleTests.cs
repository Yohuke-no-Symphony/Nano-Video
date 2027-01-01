using Avalonia.Headless.XUnit;
using NanoVideo.Application.Projects;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class InspectorLifecycleTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetiredCandidateCannotReplaceTheFrameOrCache(bool removeComponent)
    {
        var directory = Directory.CreateTempSubdirectory("nv-retired-candidate-");
        var file = ComponentProbeProject.Create(directory.FullName);
        var token = TestContext.Current.CancellationToken;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            await using var app = new McpStudioFixture(existing: file, trustFixture: true);
            var studio = app.Studio;
            var tools = studio.Window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Timeline);
            var playback = Assert.IsType<PlaybackViewModel>(Assert.IsType<TimelinePanel>(tools.Body.Content).DataContext);
            var id = studio.Document.Sequence.Tracks.Single().Clips.Single().Components.Single().Id;
            var script = Assert.Single(studio.Document.Scripts);
            await app.Host.Tasks.DrainAsync(deadline.Token);
            Assert.Equal(24, await Output());
            if (removeComponent)
            {
                Edit("public sealed class Motion { }");
            }
            else
            {
                // Both edits occur within one dispatcher turn. The first load cannot commit between them.
                Edit(script.Source.Replace("Offset +", "Offset + 100 +"));
                Edit(script.Source.Replace("Offset +", "UnknownOffset +"));
            }
            await studio.RefreshDiagnosticsAsync();
            await app.Host.Tasks.DrainAsync(deadline.Token);
            Assert.True(studio.KeepRunningVersion, playback.Status);
            Assert.Equal(script.Source, Assert.Single(Assert.IsType<ScriptVersion>(
                LastScriptBuild.Load(app.Host.DirectoryPath, file)).Scripts).Source);
            playback.Seek(.5);
            Assert.Equal(24.5, await Output());

            void Edit(string source) =>
                studio.Edit(studio.Document with { Scripts = [script with { Source = source }] });

            async Task<double> Output()
            {
                while (true)
                {
                    if (playback.Editor.ComponentValue(id, "value") is { } value)
                    {
                        return value.Scalar;
                    }
                    await Task.Delay(20, deadline.Token);
                }
            }
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CandidateMustPrepareAndEvaluateBeforeItMayReplaceTheTrustedPreview(bool prepare)
    {
        var directory = Directory.CreateTempSubdirectory("nv-candidate-");
        var file = ComponentProbeProject.Create(directory.FullName);
        var token = TestContext.Current.CancellationToken;
        try
        {
            await using var app = new McpStudioFixture(existing: file, trustFixture: true);
            var studio = app.Studio;
            var tools = studio.Window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Timeline);
            var playback = Assert.IsType<PlaybackViewModel>(Assert.IsType<TimelinePanel>(tools.Body.Content).DataContext);
            var editor = playback.Editor;
            var id = studio.Document.Sequence.Tracks.Single().Clips.Single().Components.Single().Id;
            var script = Assert.Single(studio.Document.Scripts);
            var path = Path.Combine(file.DirectoryPath, script.Path!);
            var bad = prepare
                ? script.Source.Replace("class Motion", "class Motion : IComponentPreparation")
                    .Replace("public void Evaluate", """
                        public IDisposable Prepare(ComponentPreparationContext context) =>
                            throw new InvalidOperationException("probe prepare");
                        public void Evaluate
                        """)
                : script.Source.Replace("Debug.Log(inputs.InstanceId);", "throw new InvalidOperationException(\"probe evaluate\");");
            var good = script.Source.Replace("Offset +", "Offset * 2 +");
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(20));
            async Task WaitFor(double value)
            {
                while (editor.ComponentValue(id, "value")?.Scalar != value)
                {
                    await Task.Delay(20, deadline.Token);
                }
            }
            async Task Update(string source)
            {
                await File.WriteAllTextAsync(path, source, token);
                studio.Edit(studio.Document with { Scripts = [script with { Source = source }] });
                await studio.RefreshDiagnosticsAsync();
                await app.Host.Tasks.DrainAsync(deadline.Token);
            }
            await WaitFor(24);
            await Update(bad);
            // The file watcher can publish a new disk hash after the same draft already failed preview.
            await studio.RefreshScriptsAsync();
            await app.Host.Tasks.DrainAsync(deadline.Token);
            Assert.True(studio.KeepRunningVersion);
            Assert.True(studio.TryPlaybackFile(studio.File!, out var fallback, out var status));
            Assert.Contains(prepare ? "probe prepare" : "probe evaluate", status);
            Assert.Equal(bad, Assert.Single(studio.Document.Scripts).Source);
            Assert.Equal(script.Source, Assert.Single(fallback.Document.Scripts).Source);
            Assert.Equal(script.Source, CachedSource());
            await WaitFor(24);
            studio.Attach(ProjectStore.Open(file.Path));
            await studio.RefreshDiagnosticsAsync();
            await app.Host.Tasks.DrainAsync(deadline.Token);
            Assert.True(studio.KeepRunningVersion, playback.Status);
            Assert.True(playback.CanPlay, playback.Status);
            await WaitFor(24);
            var outputPath = Path.Combine(app.Root, "fallback.png");
            await app.JobAsync("render_frame", new { timelineId = studio.Document.TimelineId, outputPath, frame = 0 },
                "script_error");
            Assert.False(File.Exists(outputPath));
            await Update(good);
            await WaitFor(48);
            Assert.False(studio.KeepRunningVersion);
            Assert.Null(studio.CompilationStatus);
            Assert.Equal(good, CachedSource());

            string CachedSource() => Assert.Single(Assert.IsType<ScriptVersion>(
                LastScriptBuild.Load(app.Host.DirectoryPath, file)).Scripts).Source;
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
