using Avalonia.Headless.XUnit;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Automation;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class McpComponentTests : IDisposable
{
    private readonly DirectoryInfo source = Directory.CreateTempSubdirectory("nv-component-mcp-");

    [AvaloniaFact]
    public async Task SafeModeSupportsDataEditsWithoutGrantingOrExecutingCode()
    {
        var file = ComponentProbeProject.Create(source.FullName);
        await using var app = new McpStudioFixture(existing: file);
        var studio = app.Studio;
        Assert.False(studio.OutputTrusted);
        var host = Layer();
        var timelineId = studio.Document.TimelineId;
        var original = Assert.Single(host.Components);
        var catalog = await app.InvokeAsync("list_component_types", new { timelineId, hostId = host.Id });
        Assert.Contains(catalog.GetProperty("types").EnumerateArray(), row => row.TryGetProperty("scriptId", out var script) &&
            script.GetGuid() == original.ScriptId && row.GetProperty("canAttach").GetBoolean());
        var style = studio.Document.Resources.Single(r => r.Extension == ".nvstyle");
        object[] edits =
        [
            new { op = "component_attach", hostId = host.Id, scriptId = original.ScriptId, tempId = "offset" },
            new { op = "property_set", objectId = "offset", field = "offset", value = 120 },
            new { op = "property_set", objectId = "offset", field = "Objects.style", assetId = style.Id },
            new { op = "key_set", objectId = "offset", field = "offset", time = new { frame = 15 }, value = 96 },
            new { op = "binding_set", objectId = host.Id, field = "Rotation", controllerId = "offset", output = "value",
                tempId = "rotation" }
        ];
        var rejected = await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([.. edits,
            new { op = "property_set", objectId = "offset", field = "offset", value = 501 }]));
        Assert.Equal(5, rejected.Details!.Value.GetProperty("operationIndex").GetInt32());
        Assert.Single(Layer().Components);
        var reply = await app.ApplyAsync(edits);
        var ids = reply.GetProperty("tempIds");
        var componentId = ids.GetProperty("offset").GetGuid();
        var bindingId = ids.GetProperty("rotation").GetGuid();
        Assert.Equal(2, Layer().Components.Length);
        Assert.Equal(componentId, Assert.Single(Layer().Drivers["Rotation"]).ControllerId);
        var consumers = await app.InvokeAsync("list_references", new { componentId });
        Assert.Contains(consumers.GetProperty("references").EnumerateArray(), row =>
            row.GetProperty("objectId").GetGuid() == host.Id && row.GetProperty("property").GetString() == "Rotation");
        var fields = await app.InvokeAsync("get_properties", new
        {
            timelineId, objectId = componentId, time = new { frame = 15 }
        });
        var values = fields.GetProperty("properties").EnumerateArray().ToArray();
        var offset = values.Single(p => p.GetProperty("field").GetString() == "offset");
        Assert.Equal(120, offset.GetProperty("manual").GetDouble());
        Assert.Equal(96, offset.GetProperty("sample").GetProperty("value").GetDouble());
        Assert.Equal("px", offset.GetProperty("unit").GetString());
        Assert.Equal(500, offset.GetProperty("maximum").GetInt32());
        var reference = values.Single(p => p.GetProperty("field").GetString() == "Objects.style");
        Assert.Equal(style.Id, reference.GetProperty("assetId").GetGuid());
        var visual = await app.InvokeAsync("get_properties", new { timelineId, objectId = host.Id, field = "Rotation" });
        var sample = visual.GetProperty("properties")[0].GetProperty("sample");
        Assert.Equal("unavailable", sample.GetProperty("source").GetString());
        var remove = new { op = "component_remove", hostId = host.Id, componentId };
        var before = studio.Revision;
        await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([remove]));
        Assert.Equal(before, studio.Revision);
        await studio.SaveProjectAsync();
        var stored = ProjectStore.Open(file.Path).Document.Sequence.Tracks[0].Clips[0].Components;
        Assert.Equal(style.Id, stored.Single(c => c.Id == componentId).Objects["style"]);
        Assert.Empty(stored.Single(c => c.Id == original.Id).Parameters);
        var path = Path.Combine(app.Root, "Unsafe.png");
        await app.JobAsync("render_frame", new { timelineId, outputPath = path, frame = 0 }, "script_untrusted");
        Assert.False(File.Exists(path));
        Assert.False(studio.OutputTrusted);
        var removed = await app.ApplyAsync([
            new { op = "binding_remove", objectId = host.Id, field = "Rotation", bindingId }, remove
        ]);
        var expectedEditId = removed.GetProperty("editId").GetGuid();
        Assert.Equal(original.Id, Assert.Single(Layer().Components).Id);
        await app.InvokeAsync("undo", new { scope = app.Scope, expectedEditId });
        Assert.Equal(2, Layer().Components.Length);
        Assert.Equal(componentId, Assert.Single(Layer().Drivers["Rotation"]).ControllerId);
        await app.InvokeAsync("redo", new { scope = app.Scope, expectedEditId });
        Assert.Single(Layer().Components);
        Assert.False(studio.OutputTrusted);

        Clip Layer() => studio.Document.Sequence.Tracks[0].Clips[0];
    }

    public void Dispose() => source.Delete(true);
}
