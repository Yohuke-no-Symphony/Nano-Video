using System.Text.Json;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Automation;
using NanoVideo.Desktop.Music;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Graph;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class McpNightVoyageTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-mcp-story-");

    [AvaloniaFact]
    public async Task ManualExtractionAndClientEditsShareOneTimelineWithoutChangingOtherWorksOrPriorKeys()
    {
        var file = await WithPatternAsync();
        await using var app = new McpStudioFixture(existing: file, trustFixture: true);
        var studio = app.Studio;
        Assert.True(studio.OutputTrusted);
        var other = new StudioController(App.CreateMainWindow(), app.Host);
        other.Attach(ProjectStore.Persist(TimelineFiles.Prepare(new(Path.Combine(root.FullName, "B", "B.nvproj"),
            ProjectDocument.CreateDefault("B")))));
        other.Window.Show();
        await app.ConnectClientAsync();
        // The fixture edited the variant source before opening. Finish the initial refresh before planning an edit.
        await studio.RefreshVariantsAsync();
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        var otherBefore = other.Document;
        var timelineId = studio.Document.TimelineId;
        var untouched = Neighbors(studio.Document);
        var stars = Clips(studio.Document).Single(item => item.Components.Length > 0);
        var title = Clips(studio.Document).Single(item => item.Kind == ClipKind.Composition);
        var graph = EffectGraphs.Create(GraphKind.Filter, "星光呼吸") with { Path = "Assets/Breath.nvgraph" };
        var plan = LayerEffectBuilder.Extract(studio.Document, stars.Id, graph, LayerEffectSelection.From(stars));
        await studio.ApplyLayerEffectAsync(plan, true);
        var data = await app.InvokeAsync("get_graph", new { graphId = graph.Id });
        var ports = data.GetProperty("effectPorts").EnumerateArray().ToArray();
        string Field(LayerEffectPort port) => ports.Single(p => p.GetProperty("id").GetGuid() == port.Id)
            .GetProperty("field").GetString()!;
        var definition = plan.Asset.Definition!;
        var gain = Field(definition.Ports.Single(p => p.Target.Property == "gain"));
        var music = Field(definition.Ports.Single(p => p.Kind == LayerEffectPortKind.Music));
        var texture = Field(definition.Ports.Single(p => p.Kind == LayerEffectPortKind.Texture));
        var original = plan.Instance.Id;
        var controllerId = Assert.Single(studio.Document.Sequence.Controllers).Id;
        var patterns = studio.Document.Assets.Where(a => a.Kind == AssetKind.Image).Select(a => a.Id).ToArray();
        var controls = await app.InvokeAsync("get_properties", new { timelineId, objectId = original });
        var properties = controls.GetProperty("properties").EnumerateArray().ToArray();
        JsonElement Property(string field) => properties.Single(p => p.GetProperty("field").GetString() == field);
        Assert.Equal(controllerId, Property(music).GetProperty("controllerId").GetGuid());
        Assert.Equal(patterns[0], Property(texture).GetProperty("assetId").GetGuid());
        var row = studio.Document.Sequence.Tracks.Single(t => t.Clips.Contains(Star(studio.Document)));
        await app.Host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        studio.Window.Width = 1280;
        Dispatcher.UIThread.RunJobs();
        studio.Window.UpdateLayout();
        var panel = studio.Window.GetVisualDescendants().OfType<TimelinePanel>().Single();
        var editor = Assert.IsType<PlaybackViewModel>(panel.DataContext).Editor;
        editor.Select(new(row.Id, stars.Id, original));
        SetPattern(patterns[2]);
        studio.Edit(studio.Document with
        {
            Sequence = TimelineProperties.ChangeClip(studio.Document.Sequence, stars.Id, clip => clip with
            {
                Curves = TimelineProperties.SetKey(clip.Curves, "Position", 1, new Keyframe(1, new Vector2(-12, 7)))
            })
        });
        object[] batch =
        [
            new { op = "effect_attach", hostId = title.Id, graphId = graph.Id, tempId = "title" },
            new { op = "binding_set", objectId = "title", field = music, controllerId },
            new { op = "binding_set", objectId = "title", field = texture, assetId = patterns[0] },
            new { op = "property_set", objectId = "title", field = gain, value = .8 },
            new { op = "property_set", objectId = original, field = gain, value = .73 }
        ];
        var proposal = await app.ApplyAsync(batch, dryRun: true);
        Assert.Equal(batch.Length, proposal.GetProperty("results").GetArrayLength());
        Lock(true);
        var locked = studio.Document;
        var rejected = await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync(batch));
        Assert.Equal("track_locked", rejected.Code);
        Assert.Equal(4, rejected.Details!.Value.GetProperty("operationIndex").GetInt32());
        Assert.Same(locked, studio.Document);
        Lock(false);
        var before = studio.Document;
        var current = editor.Selection;
        var manual = studio.Edits.Peek(timelineId, true);
        var project = studio.Edits.Peek(null, true);
        var preview = await app.ApplyAsync(batch, dryRun: true);
        Assert.Contains(original, preview.GetProperty("affectedIds").EnumerateArray().Select(v => v.GetGuid()));
        Assert.Same(before, studio.Document);
        var success = await app.ApplyAsync(batch);
        var expectedEditId = success.GetProperty("editId").GetGuid();
        var attached = success.GetProperty("tempIds").GetProperty("title").GetGuid();
        VerifyBatch(studio.Document);
        Assert.Equal(current, editor.Selection);
        await app.InvokeAsync("undo", new { scope = app.Scope, expectedEditId });
        Assert.Equal(manual, studio.Edits.Peek(timelineId, true));
        Assert.Equal(JsonSerializer.Serialize(before.Sequence), JsonSerializer.Serialize(studio.Document.Sequence));
        Assert.Empty(Clips(studio.Document).Single(c => c.Id == title.Id).Effects);
        VerifyManual(studio.Document);
        await app.InvokeAsync("redo", new { scope = app.Scope, expectedEditId });
        Assert.Equal(project, studio.Edits.Peek(null, true));
        VerifyBatch(studio.Document);
        await VerifyReplacementAsync(app);
        VerifyBatch(studio.Document);
        var saved = await app.InvokeAsync("project_save", new { });
        Assert.Equal(studio.Revision, saved.GetProperty("savedRevision").GetInt64());
        Assert.False(saved.GetProperty("hasUnsavedChanges").GetBoolean());
        var reopened = ProjectStore.Open(file.Path);
        VerifyBatch(reopened.Document);
        Assert.Equal(untouched, Neighbors(reopened.Document));
        var first = await new ProjectVersions(reopened).SaveAsync("First");
        SetPattern(patterns[0]);
        await studio.SaveProjectAsync();
        var second = await new ProjectVersions(ProjectStore.Open(file.Path)).SaveAsync("Second");
        Assert.NotEqual(first.Id, second.Id);
        var firstFrame = await Render(first.Id, "First");
        var secondFrame = await Render(second.Id, "Second");
        Assert.False(firstFrame.AsSpan().SequenceEqual(secondFrame));
        Assert.Equal(firstFrame, await Render(first.Id, "Again"));
        Assert.Same(otherBefore, other.Document);
        Assert.Equal(1, other.Revision);
        Assert.Equal(untouched, Neighbors(studio.Document));

        Clip Star(ProjectDocument document) => Clips(document).Single(item => item.Id == stars.Id);

        void Lock(bool lockedState) => studio.Edit(studio.Document with
        {
            Sequence = TimelineProperties.ChangeTrack(studio.Document.Sequence, row.Id, t => t with { Locked = lockedState })
        });

        void SetPattern(Guid id) => studio.Edit(studio.SetReference(studio.Document, original, texture, id));

        void VerifyManual(ProjectDocument document)
        {
            var star = Star(document);
            var effect = Assert.Single(star.Effects);
            Assert.Equal(original, effect.Id);
            Assert.Equal(graph.Id, effect.GraphId);
            Assert.Equal(patterns[2], effect.Bindings[texture["Bindings.".Length..]]);
            var position = star.Curves.Single(c => c.Property == "Position");
            Assert.Equal(new Vector2(-12, 7), position.Keys.Single(k => k.Time == 1).Vector);
        }

        void VerifyBatch(ProjectDocument document)
        {
            VerifyManual(document);
            var effect = Assert.Single(Clips(document).Single(c => c.Id == title.Id).Effects);
            Assert.Equal(attached, effect.Id);
            Assert.Equal(graph.Id, effect.GraphId);
            Assert.Equal(.8, effect.Parameters[gain]);
            Assert.Equal(.73, Star(document).Effects.Single().Parameters[gain]);
            Assert.Equal(controllerId, effect.Bindings[music["Bindings.".Length..]]);
        }

        async Task<byte[]> Render(string versionId, string name)
        {
            var outputPath = Path.Combine(app.Root, name + ".png");
            await app.JobAsync("render_frame", new { timelineId, outputPath, versionId, frame = 30 });
            return await File.ReadAllBytesAsync(outputPath, TestContext.Current.CancellationToken);
        }
    }

    private static async Task VerifyReplacementAsync(McpStudioFixture app)
    {
        var studio = app.Studio;
        var before = studio.Document;
        var source = Clips(before).Single(c => c.Kind == ClipKind.Audio);
        var targetId = before.Timelines.Where(t => t.Id != before.TimelineId && t.Variant is null)
            .SelectMany(t => t.Sequence.Tracks).SelectMany(t => t.Clips).Single(c => c.Kind == ClipKind.Audio).AssetId!.Value;
        using var model = new MusicReplacementViewModel(studio.File!, source.Id, new(targetId, 0, 24));
        await model.Pending;
        Assert.True(model.CanSave, model.Status);
        Assert.All(model.Toggles, input =>
        {
            Assert.False(input.Follow);
            input.Follow = true;
        });
        var next = model.Result!;
        var controller = next.Sequence.Controllers.Single();
        Assert.Null(controller.AssetId);
        var routed = next.Sequence.Tracks.Single(t => t.Id == controller.TrackId);
        Assert.Equal(targetId, routed.Clips.Single(c => c.Id == source.Id).AssetId);
        Assert.Equal(Clips(before).Select(c => (c.Id, c.Start, c.Duration)), Clips(next).Select(c => (c.Id, c.Start, c.Duration)));
        studio.Edit(next);
        var id = studio.Edits.Peek(before.TimelineId, true)!.Id;
        await app.InvokeAsync("undo", new { scope = app.Scope, expectedEditId = id });
        Assert.Equal(source.AssetId, Clips(studio.Document).Single(c => c.Id == source.Id).AssetId);
        Assert.Equal(JsonSerializer.Serialize(before.Sequence.Controllers), JsonSerializer.Serialize(studio.Document.Sequence.Controllers));
        await app.InvokeAsync("redo", new { scope = app.Scope, expectedEditId = id });
        Assert.Equal(targetId, Clips(studio.Document).Single(c => c.Id == source.Id).AssetId);
    }

    private async Task<ProjectFile> WithPatternAsync()
    {
        var file = await NightVoyage.CreateAsync(root.FullName, includeCode: true);
        var document = file.Document;
        var stars = Clips(document).Single(item => item.Components.Length > 0);
        var glow = stars.Effects.Single(e => e.Material is not null);
        var pattern = document.Assets.First(a => a.Kind == AssetKind.Image);
        var original = document.Scripts.Single(s => s.Kind == "Shader" && s.Source.Contains("float warmth;"));
        var shader = original with
        {
            Id = Guid.NewGuid(), Label = "Pattern", Path = "Assets/Pattern.hlsl", SourceHash = null,
            Source = "Texture2D<float4> pattern;\n" + original.Source.Replace("return saturate(star +",
                "return saturate(star * (0.2 + 0.8 * pattern.Sample(linearSampler, uv)) +")
        };
        var mat = new MaterialAsset(Guid.NewGuid(), shader.Id) { Values = new() { ["warmth"] = [.76f] } };
        var asset = new ProjectResource(mat.Id, "Assets/Pattern.nvmat", JsonSerializer.Serialize(mat));
        document = document with
        {
            Scripts = [.. document.Scripts, shader], Resources = [.. document.Resources, asset],
            Sequence = TimelineProperties.ChangeEffect(document.Sequence, glow.Id, effect => effect with
            {
                Material = new(mat.Id) { Textures = new() { ["pattern"] = pattern.Id } }
            })
        };
        return ProjectStore.Persist(file with { Document = document });
    }

    private static string Neighbors(ProjectDocument document) =>
        JsonSerializer.Serialize(document.Timelines.Where(t => t.Id != document.TimelineId && t.Variant is null)
            .OrderBy(t => t.Id).Select(t => t.Sequence));

    private static IEnumerable<Clip> Clips(ProjectDocument document) =>
        document.Sequence.Tracks.SelectMany(t => t.Clips);

    public void Dispose() => root.Delete(true);
}
