using System.Text.Json;
using Avalonia.Headless.XUnit;
using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Startup;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Tasks;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class PreviewImportTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PublishingLateImportOnlyRestartsPreviewForDependentResources(bool referenced)
    {
        var root = Directory.CreateTempSubdirectory("nv-preview-import-");
        var host = new StudioHost(root.FullName);
        // Hold the asset queue until preview loading has actually finished, independent of CPU speed.
        var imports = new StudioTaskService { MaximumConcurrentTasks = 1 };
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        imports.Submit(new StudioTask("Hold", _ => release.Task));
        var studio = new StudioController(App.CreateMainWindow(), host, new StudioTaskScope(imports, () => "Pulse"));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var token = deadline.Token;
        try
        {
            var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 3) { Text = new("Title") };
            var track = new Track(Guid.NewGuid(), "Title", TrackKind.Standard) { Clips = [clip] };
            var file = ProjectCreationService.Create(root.FullName, new("Pulse", 128, 72, new(24))
            {
                Sequence = new() { Tracks = [track] }
            });
            var folder = Path.Combine(file.DirectoryPath, "Assets");
            File.WriteAllBytes(Path.Combine(folder, "Pulse.mid"),
                Convert.FromHexString("4D546864000000060000000101E04D54726B0000000D00903C648360803C0000FF2F00"));
            file = AssetDatabase.Refresh(file);
            var parent = Assert.Single(file.Document.Assets);
            if (referenced)
            {
                var prepared = await ProjectImports.PrepareAsync(file, null, false, token);
                var child = Assert.Single(prepared.Apply(file.Document).Assets, asset => asset.Origin?.ParentId == parent.Id);
                var data = DataAssetDocument.From(new { Score = new AssetRef<EventScoreAsset>(child.Id) }, "Config");
                File.WriteAllText(Path.Combine(folder, "Config.nvasset"), JsonSerializer.Serialize(data));
                file = AssetDatabase.Refresh(file);
            }
            studio.Attach(file);
            studio.Window.Show();
            await host.Tasks.DrainAsync(token);
            var tool = studio.Window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Timeline);
            var model = Assert.IsType<PlaybackViewModel>(Assert.IsType<TimelinePanel>(tool.Body.Content).DataContext);
            var original = Assert.IsType<FramePipeline>(model.Editor.Pipeline);
            Assert.True(model.CanPlay);
            Assert.True(studio.PreparingPreview);
            Assert.DoesNotContain(studio.Document.Assets, asset => asset.Origin is not null);
            release.SetResult();
            while (studio.PreparingPreview)
            {
                await Task.Delay(10, token);
            }
            Assert.Contains(studio.Document.Assets, asset => asset.Origin?.ParentId == parent.Id);
            Assert.True(model.CanPlay);
            Assert.Equal(referenced, original != model.Editor.Pipeline);
        }
        finally
        {
            release.TrySetResult();
            await studio.RequestCloseAsync(UnsavedPolicy.Discard);
            root.Delete(true);
        }
    }
}
