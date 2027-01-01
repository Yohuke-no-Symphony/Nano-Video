using System.Text.Json;
using Avalonia.Headless.XUnit;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Automation;
using NanoVideo.Graph;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class McpComponentClientTests
{
    [AvaloniaFact]
    public Task SdkClientPreflightsRetriesAndRendersComponentStackWithOneUndoAndIndependentParameters() =>
        RunAsync(connect: true);

    [AvaloniaFact]
    public Task DirectRequestsRetainTheSameHistoryAndFullResolutionOutput() => RunAsync(connect: false);

    private static async Task RunAsync(bool connect)
    {
        var project = new ProjectDocument("Component client", 160, 90, new(30));
        var original = LayerClips.Create(project, ClipKind.Shape, "Card", 0, 1);
        var track = new Track(Guid.NewGuid(), "Artwork", TrackKind.Standard) { Clips = [original] };
        var locked = new Track(Guid.NewGuid(), "Locked", TrackKind.Standard)
        {
            Locked = true, Clips = [new(Guid.NewGuid(), "Reserved", ClipKind.Empty, 0, 1)]
        };
        var graph = EffectGraphs.Create(GraphKind.Property, "Angle");
        await using var app = new McpStudioFixture(project with
        {
            Sequence = new() { Tracks = [track, locked] }, Graphs = [graph]
        });
        if (connect)
        {
            await app.ConnectClientAsync();
        }
        var studio = app.Studio;
        var timelineId = studio.Document.TimelineId;
        var hostId = original.Id;
        var catalog = await app.InvokeAsync("list_component_types", new { timelineId, hostId });
        Assert.Contains(catalog.GetProperty("types").EnumerateArray(), item =>
            item.GetProperty("type").GetString() == "PositionMotion" && item.GetProperty("canAttach").GetBoolean());
        var layer = locked.Clips.Single();
        var failure = await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([
            new { op = "component_attach", hostId = layer.Id, type = "PositionMotion" }]));
        Assert.Equal("track_locked", failure.Code);
        var input = graph.Graph.Nodes.Single(node => node.Kind == "GraphInput");
        var output = graph.Graph.Nodes.Single(node => node.Kind == "GraphOutput");
        var invalid = await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([
            new { op = "edge_connect", graphId = graph.Id, from = input.Id, output = "value", to = output.Id, input = "invalid" }
        ], new { kind = "project" }));
        Assert.Equal("invalid_reference", invalid.Code);
        var revision = studio.Revision;
        var operations = new object[]
        {
            new { op = "component_attach", hostId, graphId = graph.Id, tempId = "a" },
            new { op = "component_attach", hostId, graphId = graph.Id, tempId = "b" },
            new { op = "property_set", objectId = "a", field = input.Id.ToString("N"), value = 12 },
            new { op = "binding_set", objectId = hostId, field = "Rotation", controllerId = "a", output = output.Id.ToString("N") }
        };
        var preview = await app.ApplyAsync(operations, dryRun: true);
        Assert.False(preview.GetProperty("committed").GetBoolean());
        Assert.Equal(revision, studio.Revision);
        Assert.Empty(Current().Effects);
        var request = new { scope = app.Scope, operations, expectedRevision = revision, requestId = Guid.NewGuid() };
        var committed = await app.InvokeAsync("apply_edits", request);
        Assert.True(JsonElement.DeepEquals(committed, await app.InvokeAsync("apply_edits", request)));
        Assert.Equal(revision + 1, studio.Revision);
        Assert.Equal(2, Current().Effects.Length);
        Assert.Equal(12, Current().Effects[0].Parameters[input.Id.ToString("N")]);
        Assert.Empty(Current().Effects[1].Parameters);
        var stale = await Assert.ThrowsAsync<McpFailure>(() => app.InvokeAsync("apply_edits", request with { requestId = Guid.NewGuid() }));
        Assert.Equal("revision_conflict", stale.Code);
        var image = Path.Combine(app.Root, "component.png");
        var receipt = await app.JobAsync("render_frame", new { timelineId, frame = 8, outputPath = image });
        Assert.True(receipt.GetProperty("verified").GetBoolean());
        using var bitmap = SKBitmap.Decode(image);
        Assert.NotNull(bitmap);
        Assert.Equal((160, 90), (bitmap.Width, bitmap.Height));
        Assert.NotEqual(bitmap.GetPixel(0, 0), bitmap.GetPixel(80, 45));
        var expectedEditId = committed.GetProperty("editId").GetGuid();
        await app.InvokeAsync("undo", new { scope = app.Scope, expectedEditId });
        Assert.Empty(Current().Effects);
        Assert.Empty(Current().Drivers);
        await app.InvokeAsync("redo", new { scope = app.Scope, expectedEditId });
        Assert.Equal(2, Current().Effects.Length);
        Assert.False(studio.OutputTrusted);

        Clip Current() => studio.Document.Sequence.Tracks.Single(t => t.Id == track.Id).Clips.Single();
    }
}
