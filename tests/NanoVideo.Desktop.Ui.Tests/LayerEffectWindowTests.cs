using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Effects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class LayerEffectWindowTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-layer-window-");

    [AvaloniaFact]
    public async Task ScratchAndExtractionRenderTheSameFramesAndNeverSaveTheTestLayer()
    {
        var file = await NightVoyage.CreateAsync(root.FullName, includeCode: true);
        using var extracted = LayerEffectExample.Create(file, true);
        using var scratch = LayerEffectExample.Create(file, false);
        Assert.True(extracted.Associate);
        Assert.False(scratch.Associate);
        var source = extracted.Plan!.Source;
        var created = scratch.Plan!;
        var json = JsonSerializer.Serialize(created.Asset);
        Assert.DoesNotContain(source.Id.ToString(), json);
        Assert.DoesNotContain(source.AssetId!.Value.ToString(), json);
        Assert.DoesNotContain(created.Source.Id.ToString(), json);
        Assert.DoesNotContain(file.Document.Sequence.Controllers[0].Id.ToString(), json);
        Assert.Equal(3, scratch.Values.Length);
        Assert.Equal(3, extracted.Values.Length);
        var project = created.Apply(false);
        Assert.Same(file.Document.Sequence, project.Sequence);
        var plain = TimelineProperties.ChangeClip(project.Sequence, source.Id, clip => clip with
        {
            Components = [], Drivers = [], Effects = []
        });
        var attached = project with
        {
            Sequence = LayerEffectApplication.Attach(project with { Sequence = plain }, source.Id, created.Instance)
        };
        var extractedProject = extracted.Plan.Apply(true);
        using var first = await FramePipeline.LoadAsync(file with { Document = extractedProject }, default, true);
        using var second = await FramePipeline.LoadAsync(file with { Document = attached }, default, true);
        foreach (var index in new[] { 0, 90, 239, 719 })
        {
            var original = await Pixels(first, index);
            var composed = await Pixels(second, index);
            Assert.True(original.AsSpan().SequenceEqual(composed), $"Mismatch at {index}");
        }

        async Task<byte[]> Pixels(FramePipeline renderer, long index)
        {
            var frame = await renderer.EvaluateAsync(new(index, project.FrameRate), default);
            using var image = new SKBitmap(project.Width, project.Height);
            using var canvas = new SKCanvas(image);
            frame(canvas);
            return image.Bytes;
        }
    }

    [AvaloniaTheory]
    [InlineData("zh-CN", true)]
    [InlineData("en-US", false)]
    [InlineData("ja-JP", true)]
    public async Task SharedWindowShowsRealPreviewAndCancelsWithoutSaving(string locale, bool extract)
    {
        var previous = UiLanguage.Current;
        UiLanguage.Use(locale, initialize: true);
        var file = await NightVoyage.CreateAsync(root.FullName, includeCode: true);
        using var model = LayerEffectExample.Create(file, extract);
        var window = new LayerEffectEditorWindow(model);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            using var image = window.CaptureRenderedFrame();
            var save = window.FindControl<Button>("Accept")!;
            Assert.True(save.IsEnabled, model.Status);
            Assert.Contains(window.GetVisualDescendants().OfType<NumericUpDown>(), item => item.Value == .38m);
            await model.PreviewAsync();
            Assert.True(model.Preview != null, model.PreviewStatus);
            var title = window.FindControl<TextBox>("EffectName")!;
            title.Text = "../bad";
            Assert.False(save.IsEnabled);
            Assert.Null(model.Preview);
            title.Text = "Breath";
            Assert.True(save.IsEnabled, model.Status);
            if (extract)
            {
                Assert.Equal(2, window.GetVisualDescendants().OfType<RadioButton>().Count(button => button.IsVisible));
                model.Associate = false;
                Assert.Same(file.Document.Sequence, model.Plan!.Apply(false).Sequence);
                model.Associate = true;
                var component = Assert.Single(model.Steps, item => item.ComponentId.HasValue);
                component.Included = false;
                Assert.False(save.IsEnabled);
                component.Included = true;
                Assert.True(save.IsEnabled, model.Status);
            }
            else
            {
                var current = Assert.Single(model.Connections);
                current.InputMax = current.InputMin;
                Assert.False(save.IsEnabled);
                current.InputMax = .029m;
                Assert.True(save.IsEnabled, model.Status);
                model.RemoveConnection(current);
                Assert.Empty(model.Connections);
                var before = model.Steps[0];
                model.MoveStep(before, 1);
                Assert.Same(before, model.Steps[1]);
            }
        }
        finally
        {
            window.Close();
            UiLanguage.Use(previous, initialize: true);
        }
        Assert.False(File.Exists(Path.Combine(file.DirectoryPath, "Assets", "Breath.nvgraph")));
        Assert.DoesNotContain(ProjectStore.Open(file.Path).Document.Graphs, item => item.Name == "Breath");
    }

    [AvaloniaFact]
    public void TimelineMenuUsesTheClickedLayerAndDoesNotExtractFromAnAmbiguousSelection()
    {
        var step = new EffectInstance(Guid.NewGuid(), Guid.NewGuid());
        var first = new Clip(Guid.NewGuid(), "First", ClipKind.Shape, 0, 2) { Effects = [step], Shape = new() };
        var second = new Clip(Guid.NewGuid(), "Second", ClipKind.Shape, 2, 2) { Shape = new() };
        var track = new Track(Guid.NewGuid(), "Scene", TrackKind.Standard) { Clips = [first, second] };
        var document = ProjectDocument.CreateDefault("Demo") with { Sequence = new() { Tracks = [track] } };
        var playback = new PlaybackViewModel();
        var editor = playback.Editor;
        playback.Configure(document, 4);
        editor.Show(document);
        var board = new TimelineBoard(editor);
        var row = editor.Rows.First();
        Guid? selected = null;
        editor.LayerEffectRequested += id => selected = id;
        MenuItem Item(Clip clip) => board.CreateContextMenu(row, clip, 1).Items.OfType<MenuItem>()
            .Single(item => Equals(item.Header, UiLanguage.Get("LayerEffectExtract")));
        Assert.False(Item(second).IsEnabled);
        Item(first).Command!.Execute(null);
        Assert.Equal(first.Id, selected);
        editor.Select(new(track.Id, second.Id), true);
        Assert.False(Item(first).IsEnabled);
    }

    public void Dispose() => root.Delete(true);
}
