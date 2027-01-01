using Avalonia.Headless.XUnit;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Automation;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class McpComponentStackTests
{
    [AvaloniaFact]
    public async Task TrackAndGroupOfferTheSameFiltersAndUndoAsOneEdit()
    {
        var group = new Track(Guid.NewGuid(), "Group", TrackKind.Group);
        var track = new Track(Guid.NewGuid(), "Layer", TrackKind.Standard) { ParentId = group.Id };
        var doc = new ProjectDocument("Track components", 128, 72, new(30))
        {
            Sequence = new() { Tracks = [group, track] }
        };
        await using var app = new McpStudioFixture(doc);
        foreach (var host in new[] { track, group })
        {
            var menu = await app.InvokeAsync("list_component_types",
                new { timelineId = app.Studio.Document.TimelineId, hostId = host.Id });
            var types = menu.GetProperty("types").EnumerateArray().ToDictionary(row => row.GetProperty("type").GetString()!);
            Assert.True(types["Graph"].GetProperty("canAttach").GetBoolean());
            Assert.True(types["MaterialEffect"].GetProperty("canAttach").GetBoolean());
            Assert.False(types["TextMotion"].GetProperty("canAttach").GetBoolean());
            var edit = await app.ApplyAsync([
                new { op = "component_attach", hostId = host.Id, type = "Graph" },
                new { op = "component_attach", hostId = host.Id, type = "MaterialEffect" }
            ]);
            Track Current() => app.Studio.Document.Sequence.Tracks.Single(t => t.Id == host.Id);
            Assert.Equal([EffectRole.Graph, EffectRole.MaterialEffect], Current().Effects.Select(e => e.Role));
            await app.InvokeAsync("undo", new { scope = app.Scope, expectedEditId = edit.GetProperty("editId").GetGuid() });
            Assert.Empty(Current().Effects);
        }
    }

    [AvaloniaFact]
    public async Task RequiredTransformExclusiveContentAndMaskUseTheirDedicatedOperations()
    {
        var clip = new Clip(Guid.NewGuid(), "Card", ClipKind.Text, 0, 2)
        {
            Text = new("Hello"), Box = new(112, 48)
        };
        var doc = new ProjectDocument("Mask", 128, 72, new(20))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Card", TrackKind.Standard) { Clips = [clip] }] }
        };
        await using var app = new McpStudioFixture(doc);
        var menu = await app.InvokeAsync("list_component_types", new { timelineId = app.Studio.Document.TimelineId, hostId = clip.Id });
        var types = menu.GetProperty("types").EnumerateArray().ToDictionary(row => row.GetProperty("type").GetString()!);
        Assert.True(types["Transform"].GetProperty("required").GetBoolean());
        Assert.Equal("content_replace", types["Movie"].GetProperty("operation").GetString());
        Assert.Equal("ContentComponent", types["Movie"].GetProperty("multiplicityGroup").GetString());
        Assert.False(types["Movie"].GetProperty("canAttach").GetBoolean());
        Assert.True(types["Movie"].GetProperty("canReplace").GetBoolean());
        var action = types["Mask"].GetProperty("operation").GetString();
        var result = await app.ApplyAsync([
            new { op = action, clipId = clip.Id, enabled = true, kind = "path", inverted = true },
            new { op = "property_set", objectId = clip.Id, field = "MaskFeather", value = 3.5 }
        ]);
        Clip Current() => app.Studio.Document.Sequence.Tracks.Single().Clips.Single();
        Assert.True(Current().Mask!.Inverted);
        Assert.Equal(VectorKind.Path, Current().Mask!.Kind);
        Assert.Equal(3, Current().Mask!.Points.Length);
        Assert.Equal(112, Current().Mask!.Width);
        Assert.Equal(3.5, Current().Mask!.Feather);
        await app.InvokeAsync("undo", new { scope = app.Scope, expectedEditId = result.GetProperty("editId").GetGuid() });
        Assert.Null(Current().Mask);
    }

    [AvaloniaFact]
    public async Task MaskQueryAndExplicitEnableRespectThePreservedPathAndItsAnimation()
    {
        var mask = new LayerMask
        {
            Disabled = true, Kind = VectorKind.Path, Feather = 3, Width = 70, Height = 60,
            Points = [new(0, 0), new(20, 40), new(60, 0)]
        };
        var clip = new Clip(Guid.NewGuid(), "Layer", ClipKind.Shape, 0, 2)
        {
            Shape = new(), Mask = mask, Curves = [new("MaskFeather", [new(0, 3), new(1, 5)])]
        };
        var doc = new ProjectDocument("Mask", 128, 72, new(20))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] }] }
        };
        await using var app = new McpStudioFixture(doc);
        Clip Current() => app.Studio.Document.Sequence.Tracks.Single().Clips.Single();
        async Task<bool> Enabled()
        {
            var detail = await app.InvokeAsync("get_clip", new { timelineId = app.Studio.Document.TimelineId, clipId = clip.Id });
            return detail.GetProperty("componentStack").EnumerateArray()
                .Single(item => item.GetProperty("type").GetString() == "Mask").GetProperty("enabled").GetBoolean();
        }
        var saved = ProjectStore.Open(app.Studio.File!.Path).Document.Sequence.Tracks.Single().Clips.Single();
        Assert.True(saved.Mask!.Disabled);
        Assert.False(await Enabled());
        var edit = await app.ApplyAsync([new { op = "mask_set", clipId = clip.Id, enabled = true }]);
        Assert.True(await Enabled());
        Assert.Equal(mask.Points, Current().Mask!.Points);
        Assert.Equal(clip.Curves[0].Keys, Current().Curves.Single().Keys);
        await app.InvokeAsync("undo", new { scope = app.Scope, expectedEditId = edit.GetProperty("editId").GetGuid() });
        Assert.False(await Enabled());
        await app.ApplyAsync([new { op = "mask_set", clipId = clip.Id, enabled = false }]);
        Assert.Null(Current().Mask);
    }

    [AvaloniaFact]
    public async Task MovieReplacementPreservesTimingDetectsAudioAndExtendsTheShorterSource()
    {
        var folder = Directory.CreateTempSubdirectory("nv-mcp-movie-");
        try
        {
            var movie = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, Path.Combine(folder.FullName, "movie.mkv"));
            var shortMovie = movie with { Id = Guid.NewGuid(), Path = Path.Combine(folder.FullName, "silent.mkv") };
            await InspectorFixtures.MakeVideo(movie.Path, true);
            await InspectorFixtures.MakeVideo(shortMovie.Path, false);
            var host = new Clip(Guid.NewGuid(), "Footage", ClipKind.Empty, 1, 2.5);
            var project = new ProjectDocument("Movie", 128, 72, new(20))
            {
                Assets = [movie, shortMovie],
                Sequence = new() { Tracks = [new(Guid.NewGuid(), "Scene", TrackKind.Standard) { Clips = [host] }] }
            };
            await using var app = new McpStudioFixture(project);
            var history = await app.ApplyAsync([
                new { op = "content_replace", clipId = host.Id, kind = "movie", assetId = movie.Id, sourceInSeconds = .25 },
                new { op = "component_attach", hostId = host.Id, type = "PositionMotion" }
            ]);
            Clip Current() => app.Studio.Document.Sequence.Tracks.SelectMany(t => t.Clips).Single(c => c.Id == host.Id);
            Assert.True(Current().HasSound);
            Assert.False(Current().ExtendSource);
            var motion = Assert.Single(Current().Effects);
            var replaced = await app.ApplyAsync([
                new { op = "content_replace", clipId = host.Id, kind = "movie", assetId = shortMovie.Id, detachAudio = true }
            ]);
            Assert.NotEqual(history.GetProperty("editId").GetGuid(), replaced.GetProperty("editId").GetGuid());
            Assert.Equal(.25, Current().SourceIn.TotalSeconds);
            Assert.Equal(1, Current().Start);
            Assert.Equal(2.5, Current().Duration.TotalSeconds);
            Assert.True(Current().ExtendSource);
            Assert.False(Current().HasSound);
            Assert.Equal(motion.Id, Assert.Single(Current().Effects).Id);
            var sound = app.Studio.Document.Sequence.Tracks.SelectMany(t => t.Clips).Single(c => c.Kind == ClipKind.Audio);
            Assert.Equal(movie.Id, sound.AssetId);
            await app.InvokeAsync("undo", new { scope = app.Scope, expectedEditId = replaced.GetProperty("editId").GetGuid() });
            Assert.Equal(movie.Id, Current().AssetId);
            Assert.True(Current().HasSound);
            Assert.Single(app.Studio.Document.Sequence.Tracks.SelectMany(t => t.Clips));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task ContainerEditHasOneHistoryEntryAndDisabledComponentsRetainValuesAcrossRebinding()
    {
        await using var app = new McpStudioFixture();
        var studio = app.Studio;
        var timelineId = studio.Document.TimelineId;
        var edits = new object[]
        {
            new { op = "track_add", name = "Titles", tempId = "track" },
            new { op = "clip_empty_add", trackId = "track", start = new { frame = 0 }, duration = new { seconds = 3 }, tempId = "title" },
            new { op = "content_replace", clipId = "title", kind = "text", text = "Original" },
            new { op = "property_set", objectId = "title", field = "FontSize", value = 38 },
            new { op = "content_replace", clipId = "title", kind = "text" },
            new { op = "component_attach", hostId = "title", type = "TextMotion", tempId = "letters" },
            new { op = "component_attach", hostId = "title", type = "PositionMotion", tempId = "position" },
            new { op = "component_attach", hostId = "title", type = "PositionMotion", tempId = "other" },
            new { op = "property_set", objectId = "letters", field = "Amplitude", value = new[] { 8, -24 } },
            new { op = "component_reorder", hostId = "title", componentId = "other", destinationId = "position" },
            new { op = "component_set", hostId = "title", componentId = "position", enabled = false, start = new { seconds = .5 } },
            new { op = "component_set", hostId = "title", componentId = "title", enabled = false },
            new { op = "component_set", hostId = "title", componentId = "title", enabled = true },
            new { op = "component_attach", hostId = "title", type = "ContentMaterial" }
        };
        var before = studio.Document;
        await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([.. edits,
            new { op = "component_attach", hostId = "title", type = "ContentMaterial" }]));
        await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([.. edits,
            new { op = "property_set", objectId = "letters", field = "Frequency", value = -1 }]));
        await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([.. edits,
            new { op = "component_reorder", hostId = "title", componentId = "letters", destinationId = "position" }]));
        Assert.True((await app.ApplyAsync(edits, dryRun: true)).GetProperty("changed").GetBoolean());
        Assert.Same(before, studio.Document);
        var response = await app.ApplyAsync(edits);
        var names = response.GetProperty("tempIds");
        var clipId = names.GetProperty("title").GetGuid();
        var letters = names.GetProperty("letters").GetGuid();
        Clip Current() => studio.Document.Sequence.Tracks.SelectMany(t => t.Clips).Single(c => c.Id == clipId);
        Assert.Equal("Original", Current().Text?.Content);
        Assert.Equal(38, Current().Text?.FontSize);
        Assert.False(Current().ContentDisabled);
        Assert.Equal(names.GetProperty("other").GetGuid(), Current().Effects[1].Id);
        Assert.False(Current().Effects[2].Enabled);
        Assert.Equal(.5, Current().Effects[2].Start.TotalSeconds);
        var detail = await app.InvokeAsync("get_clip", new { timelineId, clipId });
        Assert.Equal(6, detail.GetProperty("componentStack").GetArrayLength());
        var menu = await app.InvokeAsync("list_component_types", new { timelineId, hostId = clipId });
        var material = menu.GetProperty("types").EnumerateArray().Single(item => item.GetProperty("type").GetString() == "ContentMaterial");
        Assert.False(material.GetProperty("canAttach").GetBoolean());
        var current = Current();
        var expectedEditId = response.GetProperty("editId").GetGuid();
        await app.InvokeAsync("undo", new { scope = app.Scope, expectedEditId });
        Assert.DoesNotContain(studio.Document.Sequence.Tracks.SelectMany(t => t.Clips), c => c.Id == clipId);
        await app.InvokeAsync("redo", new { scope = app.Scope, expectedEditId });
        Assert.Equal(current.Name, Current().Name);
        await app.ApplyAsync([new { op = "content_replace", clipId, kind = "shape" }]);
        Assert.True(Current().Effects[0].MissingDependency);
        var rebind = new { op = "component_rebind", hostId = clipId, componentId = letters };
        await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([rebind]));
        await app.ApplyAsync([new { op = "content_replace", clipId, kind = "text", text = "Updated" }, rebind,
            new { op = "component_remove", hostId = clipId, componentId = names.GetProperty("other").GetGuid() }]);
        Assert.True(Current().Effects[0].Enabled);
        Assert.False(Current().Effects[0].MissingDependency);
        Assert.Equal(new Vector2(8, -24), Current().Effects[0].VectorParameters["Amplitude"]);
        await studio.SaveProjectAsync();
        var stored = ProjectStore.Open(studio.File!.Path).Document.Sequence.Tracks.SelectMany(t => t.Clips).Single(c => c.Id == clipId);
        Assert.Equal(3, stored.Effects.Length);
        Assert.Equal("Updated", stored.Text?.Content);
    }

    [AvaloniaFact]
    public async Task SameTransitionPresetChoosesEntranceCutAndExitWithCutTakingPriority()
    {
        await using var app = new McpStudioFixture();
        var graphId = TransitionPresets.All[0].Id;
        object Place(string clipId, double localSeconds) => new
        {
            op = "transition_apply", clipId, graphId, time = new { localSeconds }, duration = new { seconds = .4 }
        };
        var edits = new object[]
        {
            new { op = "track_add", name = "A", tempId = "track" },
            new { op = "clip_insert", kind = "shape", trackId = "track", start = new { frame = 0 }, duration = new { seconds = 2 }, tempId = "a" },
            new { op = "clip_insert", kind = "shape", trackId = "track", start = new { seconds = 2 }, duration = new { seconds = 2 }, tempId = "b" },
            Place("a", 0), Place("a", 2), Place("b", 2)
        };
        var invalid = await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([.. edits, Place("a", 1)]));
        Assert.Equal("invalid_time", invalid.Code);
        var receipt = await app.ApplyAsync(edits);
        Assert.Equal(["entrance", "cut", "exit"], receipt.GetProperty("results").EnumerateArray().Skip(3)
            .Select(row => row.GetProperty("placement").GetString()));
        var track = app.Studio.Document.Sequence.Tracks.Single(t => t.Id == receipt.GetProperty("tempIds").GetProperty("track").GetGuid());
        Assert.Equal(graphId, Assert.Single(track.Transitions).Effect.GraphId);
        Assert.Equal(EffectRole.Entrance, Assert.Single(track.Clips[0].Effects).Role);
        Assert.Equal(EffectRole.Exit, Assert.Single(track.Clips[1].Effects).Role);
        Assert.Equal(1.6, track.Clips[1].Start, 8);
        var midpoint = await app.ApplyAsync([Place(track.Clips[1].Id.ToString(), .2)]);
        var placed = midpoint.GetProperty("results")[0];
        Assert.Equal("cut", placed.GetProperty("placement").GetString());
        Assert.Equal(track.Transitions[0].Id, placed.GetProperty("transitionId").GetGuid());
        Assert.Equal(track.Transitions[0].Effect.Id, placed.GetProperty("effectId").GetGuid());
    }
}
