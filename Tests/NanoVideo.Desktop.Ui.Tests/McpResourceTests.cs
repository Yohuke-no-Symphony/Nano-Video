using System.Text.Json;
using Avalonia.Headless.XUnit;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Automation;
using NanoVideo.Graph;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class McpResourceTests
{
    [AvaloniaFact]
    public async Task UniqueContentMaterialGroupEffectsAndParticleMaterialKeepSeparateIdentities()
    {
        var material = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid());
        var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 1) { Text = new("Title") };
        var group = new Track(Guid.NewGuid(), "Group", TrackKind.Group);
        var layer = new Track(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip], ParentId = group.Id };
        var document = new ProjectDocument("Slots", 80, 48, new(24))
        {
            Sequence = new() { Tracks = [group, layer] },
            Scripts = [new(material.ShaderId, "Shader", "Paint", """
                float4 PSMain() : SV_Target { return float4(1, 0, 0, 1); }
                """, []) { Path = "Assets/Paint.hlsl" }],
            Resources = [new(material.Id, "Assets/Paint.nvmat", JsonSerializer.Serialize(material))]
        };
        await using var app = new McpStudioFixture(document);
        var preset = VfxPresets.All.First();
        var port = preset.Graph.Nodes.First(n => n.Kind == "GraphInput" && n.Ports[0].Type == "Number");
        var key = port.Id.ToString("N");
        var edit = await app.ApplyAsync([
            new { op = "property_set", objectId = clip.Id, field = "ContentMaterial", assetId = material.Id },
            new { op = "effect_attach", hostId = group.Id, materialId = material.Id },
            new { op = "component_attach", hostId = group.Id, type = "MaterialEffect", materialId = material.Id },
            new { op = "component_attach", hostId = clip.Id, type = "VisualEffect", graphId = preset.Id,
                materialId = material.Id, tempId = "particles" },
            new { op = "property_set", objectId = "particles", field = key, value = 21 }
        ]);
        var particles = edit.GetProperty("tempIds").GetProperty("particles").GetGuid();
        var tracks = app.Studio.Document.Sequence.Tracks;
        Assert.Equal(2, tracks[0].Effects.Length);
        Assert.All(tracks[0].Effects, e => Assert.Equal(EffectRole.MaterialEffect, e.Role));
        var updated = Assert.Single(tracks[1].Clips);
        Assert.Equal(material.Id, updated.ContentMaterial?.Material?.MaterialId);
        Assert.Equal(21, updated.Effects.Single(e => e.Id == particles).Parameters[key]);
        Assert.Equal(material.Id, updated.Effects.Single(e => e.Id == particles).Material?.MaterialId);
        var query = await app.InvokeAsync("get_properties", new { app.Studio.Document.TimelineId, objectId = particles });
        var fields = query.GetProperty("properties").EnumerateArray().ToArray();
        Assert.Contains(fields, field => field.GetProperty("field").GetString() == "GraphId");
        Assert.Contains(fields, field => field.GetProperty("field").GetString() == "MaterialId");
        Assert.Equal(21, fields.Single(field => field.GetProperty("field").GetString() == key).GetProperty("manual").GetDouble());
        await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([
            new { op = "component_attach", hostId = clip.Id, type = "ContentMaterial", materialId = material.Id }]));
    }

    [AvaloniaFact]
    public async Task RebindingTextStylePreservesLocalOverridesUntilExplicitlyReverted()
    {
        var first = new TextStyleAsset(Guid.NewGuid(), new() { FontSize = 72, FontAssetId = DefaultFonts.SansId });
        var second = new TextStyleAsset(Guid.NewGuid(), new() { FontSize = 48, FontAssetId = DefaultFonts.SerifId });
        var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 1) { Text = new("Caption") };
        var track = new Track(Guid.NewGuid(), "Titles", TrackKind.Standard) { Clips = [clip] };
        await using var app = new McpStudioFixture(ProjectDocument.CreateDefault("Fonts") with
        {
            Resources =
            [
                new(first.Id, "Assets/A.nvstyle", JsonSerializer.Serialize(first)),
                new(second.Id, "Assets/B.nvstyle", JsonSerializer.Serialize(second))
            ],
            Sequence = new() { Tracks = [track] }
        });
        TextLayer Read() => app.Studio.Document.Sequence.Tracks.Single().Clips.Single().Text!;
        var font = new { op = "property_set", objectId = clip.Id, field = "FontAssetId", assetId = DefaultFonts.SansId };
        await app.ApplyAsync([
            new { op = "property_set", objectId = clip.Id, field = "StyleId", assetId = first.Id },
            font,
            new { op = "property_set", objectId = clip.Id, field = "FontSize", value = 96 },
            new { op = "property_set", objectId = clip.Id, field = "StyleId", assetId = second.Id }
        ]);
        Assert.Equal(second.Id, Read().StyleId);
        Assert.Equal(DefaultFonts.SansId, Read().FontAssetId);
        Assert.Contains(nameof(TextStyle.FaceIndex), Read().Overrides);
        Assert.Equal(96, Read().FontSize);
        Assert.False((await app.ApplyAsync([font])).GetProperty("changed").GetBoolean());
        await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([
            new { op = "property_set", objectId = clip.Id, field = "Family", text = "System font" }]));
        await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([
            new { op = "property_set", objectId = clip.Id, field = "FaceIndex", value = 4096 }]));
        await app.ApplyAsync([new { op = "property_set", objectId = clip.Id, field = "FontAssetId", mode = "inherit" }]);
        Assert.Equal(DefaultFonts.SerifId, Read().FontAssetId);
        Assert.Equal([nameof(TextStyle.FontSize)], Read().Overrides);
        await app.ApplyAsync([new { op = "property_set", objectId = clip.Id, field = "StyleId", assetId = (Guid?)null }]);
        Assert.Null(Read().StyleId);
        Assert.Empty(Read().Overrides);
        Assert.Equal(DefaultFonts.SerifId, Read().FontAssetId);
        Assert.Equal(96, Read().FontSize);
        Assert.Equal("Caption", Read().Content);
    }

    [AvaloniaFact]
    public async Task LinkedStyleUsesDifferentHistoriesForMasterAndLocalOverrides()
    {
        var style = new TextStyleAsset(Guid.NewGuid(), new() { FontSize = 72 });
        var row = new ProjectResource(style.Id, "Assets/Title.nvstyle", JsonSerializer.Serialize(style));
        var left = new Clip(Guid.NewGuid(), "One", ClipKind.Text, 0, 1) { Text = new("One") };
        var right = left with { Id = Guid.NewGuid(), Start = 1, Text = new("Two") };
        var track = new Track(Guid.NewGuid(), "Titles", TrackKind.Standard) { Clips = [left, right] };
        await using var app = new McpStudioFixture(ProjectDocument.CreateDefault("Fonts") with
        {
            Resources = [row], Sequence = new() { Tracks = [track] }
        });
        var project = new { kind = "project" };
        var timelineId = app.Studio.Document.TimelineId;
        await app.ApplyAsync([
            new { op = "property_set", objectId = left.Id, field = "StyleId", assetId = style.Id },
            new { op = "property_set", objectId = right.Id, field = "StyleId", assetId = style.Id },
            new { op = "property_set", objectId = left.Id, field = "FontSize", value = 48 }
        ]);
        var source = new { op = "property_set", objectId = style.Id, mode = "shared", field = "FontSize", value = 86.4 };
        var preview = await app.ApplyAsync([source], project, true);
        var ids = preview.GetProperty("affectedIds").EnumerateArray().Select(e => e.GetGuid()).ToArray();
        Assert.Contains(right.Id, ids);
        Assert.DoesNotContain(left.Id, ids);
        var masterEdit = await app.ApplyAsync([source], project);
        async Task<double> Font(Guid objectId)
        {
            var props = await app.InvokeAsync("get_properties", new { timelineId, objectId, field = "FontSize" });
            return props.GetProperty("properties")[0].GetProperty("manual").GetDouble();
        }
        Assert.Equal(48, await Font(left.Id));
        Assert.Equal(86.4, await Font(right.Id), 6);
        await app.InvokeAsync("undo", new { scope = project, expectedEditId = masterEdit.GetProperty("editId").GetGuid() });
        Assert.Equal(48, await Font(left.Id));
        Assert.Equal(72, await Font(right.Id));
        await app.ApplyAsync([new { op = "property_set", objectId = left.Id, field = "FontSize", mode = "inherit" }]);
        Assert.Equal(72, await Font(left.Id));
    }

    [AvaloniaFact]
    public async Task TextureSlotChecksTypeVisibilityOverrideInheritanceAndUndoBeforeReopen()
    {
        var material = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid());
        var clip = new Clip(Guid.NewGuid(), "Layer", ClipKind.Shape, 0, 1) { Shape = new() };
        var track = new Track(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] };
        var document = new ProjectDocument("Texture", 64, 64, new(30))
        {
            Sequence = new() { Tracks = [track] },
            Scripts = [new(material.ShaderId, "Shader", "Pattern", """
                Texture2D<float4> pattern;
                // @gradient "Palette"
                Texture2D<float4> palette;
                // @hide
                Texture2D<float4> hidden;
                float4 PSMain() : SV_Target { return pattern.Load(int3(0, 0, 0)); }
                """, []) { Path = "Assets/Pattern.hlsl" }],
            Resources = [new(material.Id, "Assets/Pattern.nvmat", JsonSerializer.Serialize(material))]
        };
        await using var app = new McpStudioFixture(document);
        async Task<Guid> Add(string name, SKColor color)
        {
            var path = Path.Combine(app.Root, name + ".png");
            using var bitmap = new SKBitmap(8, 8);
            bitmap.Erase(color);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            await File.WriteAllBytesAsync(path, data.ToArray());
            var imported = await app.JobAsync("import_media", new { path, mode = "copy" });
            return imported.GetProperty("assets")[0].GetProperty("assetId").GetGuid();
        }
        var green = await Add("green", SKColors.Green);
        var blue = await Add("blue", SKColors.Blue);
        var scope = new { kind = "project" };
        var timelineId = app.Studio.Document.TimelineId;
        const string SLOT = "Textures.pattern";
        var active = await app.ApplyAsync([
            new { op = "effect_attach", hostId = clip.Id, materialId = material.Id, tempId = "a" },
            new { op = "effect_attach", hostId = clip.Id, materialId = material.Id, tempId = "b" }
        ]);
        var a = active.GetProperty("tempIds").GetProperty("a").GetGuid();
        var b = active.GetProperty("tempIds").GetProperty("b").GetGuid();
        async Task<JsonElement> Get(Guid objectId)
        {
            var props = await app.InvokeAsync("get_properties", new { timelineId, objectId, field = SLOT });
            return props.GetProperty("properties")[0];
        }
        await app.ApplyAsync([new { op = "property_set", objectId = material.Id, field = SLOT, mode = "shared", assetId = green }], scope);
        Assert.True((await Get(a)).GetProperty("isInherited").GetBoolean());
        var badBinding = await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([
            new { op = "binding_set", objectId = a, field = SLOT, assetId = blue, operation = "add" }
        ]));
        Assert.Equal("invalid_arguments", badBinding.Code);
        Assert.True((await Get(a)).GetProperty("isInherited").GetBoolean());
        var types = (await Get(a)).GetProperty("acceptedTypes").EnumerateArray().Select(e => e.GetString());
        Assert.Equal(["Image", "Video"], types);
        await app.ApplyAsync([new { op = "property_set", objectId = a, field = SLOT, assetId = green }]);
        Assert.True((await Get(a)).GetProperty("isOverride").GetBoolean());
        var change = new { op = "property_set", objectId = material.Id, mode = "shared", field = SLOT, assetId = blue };
        var preflight = await app.ApplyAsync([change], scope, true);
        var ids = preflight.GetProperty("affectedIds").EnumerateArray().Select(e => e.GetGuid()).ToArray();
        Assert.DoesNotContain(a, ids);
        Assert.Contains(b, ids);
        await app.ApplyAsync([change], scope);
        Assert.Equal(green, (await Get(a)).GetProperty("assetId").GetGuid());
        Assert.Equal(blue, (await Get(b)).GetProperty("assetId").GetGuid());
        var revert = await app.ApplyAsync([new { op = "property_set", objectId = a, field = SLOT, mode = "inherit" }]);
        var inherited = revert.GetProperty("results")[0];
        Assert.Equal(blue, inherited.GetProperty("assetId").GetGuid());
        Assert.Equal(material.Id, inherited.GetProperty("inheritedFrom").GetGuid());
        Assert.True(inherited.GetProperty("isInherited").GetBoolean());
        Assert.Equal(blue, (await Get(a)).GetProperty("assetId").GetGuid());
        await app.InvokeAsync("undo", new { scope = app.Scope, expectedEditId = revert.GetProperty("editId").GetGuid() });
        Assert.Equal(green, (await Get(a)).GetProperty("assetId").GetGuid());
        foreach (var item in new[] { ("Textures.hidden", blue), ("Textures.palette", blue), (SLOT, material.Id), (SLOT, Guid.NewGuid()) })
        {
            var error = await Assert.ThrowsAsync<McpFailure>(() => app.ApplyAsync([
                new { op = "property_set", objectId = a, field = item.Item1, assetId = item.Item2 }
            ]));
            Assert.Equal("invalid_reference", error.Code);
        }
        await app.Studio.SaveProjectAsync();
        var saved = ProjectStore.Open(app.Studio.File!.Path).Document;
        var layer = saved.Sequence.Tracks[0].Clips[0];
        Assert.Equal(green, layer.Effects[0].Material!.Textures["pattern"]);
        Assert.Empty(layer.Effects[1].Material!.Textures);
        Assert.Equal(blue, JsonSerializer.Deserialize<MaterialAsset>(saved.Resources.Single(r => r.Id == material.Id).Source)!.Textures["pattern"]);
    }
}
