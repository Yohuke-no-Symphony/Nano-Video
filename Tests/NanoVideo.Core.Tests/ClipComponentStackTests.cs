using System.Text.Json;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Core.Tests;

public sealed class ClipComponentStackTests
{
    [Fact]
    public void EverySourceOccupiesOneFamilyAndTransformsHaveOneIdentity()
    {
        foreach (var kind in Enum.GetValues<ClipKind>())
        {
            var clip = new Clip(Guid.NewGuid(), "Title", kind, 0, 4);
            Assert.Same(clip.Transform, clip.GetComponent<ClipTransform>());
            Assert.Same(clip.Transform, Assert.Single(clip.MountedComponents.OfType<ClipTransform>()));
            Assert.Equal(kind, clip.Kind);
            Assert.Equal(kind == ClipKind.Empty ? 0 : 1, clip.MountedComponents.OfType<ContentComponent>().Count());
            Assert.Equal(kind == ClipKind.Empty, clip.GetComponent<ContentComponent>() is null);
        }
        Assert.True(typeof(ContentComponent).IsDefined(typeof(DisallowMultipleComponentAttribute), false));
    }

    [Fact]
    public void LegacyProjectionAndTypedStorageHaveOneSourceOfTruth()
    {
        var title = new TextLayer("First");
        var effect = new EffectInstance(Guid.NewGuid(), Guid.NewGuid()) { Role = EffectRole.VisualEffect };
        var script = new ScriptComponent(Guid.NewGuid(), Guid.NewGuid());
        var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 3)
        {
            Text = title, Mask = new(), Components = [script], Effects = [effect]
        };
        Assert.Same(title, clip.GetComponent<TextContent>()!.Text);
        Assert.Same(effect, clip.GetComponent<EffectInstance>());
        Assert.Same(script, clip.GetComponent<ScriptComponent>());
        Assert.Same(clip.Mask, clip.GetComponent<LayerMask>());
        var moved = clip with { Transform = clip.Transform with { Rotation = 25 }, Text = title with { Content = "Next" } };
        Assert.Equal("First", clip.Text!.Content);
        Assert.Equal("Next", moved.GetComponent<TextContent>()!.Text!.Content);
        Assert.Equal(0, clip.Transform.Rotation);
        Assert.Equal(25, moved.ComponentStack.Transform.Rotation);
        var json = JsonSerializer.SerializeToElement(moved);
        Assert.False(json.TryGetProperty(nameof(Clip.ComponentStack), out _));
        var copy = json.Deserialize<Clip>()!;
        Assert.Equal("Next", copy.GetComponent<TextContent>()!.Text!.Content);
        Assert.Equal(json.GetRawText(), JsonSerializer.Serialize(copy));
        Assert.Equal(EffectRole.VisualEffect, copy.GetComponent<EffectInstance>()!.Role);
        Assert.Equal(25, copy.GetComponent<ClipTransform>()!.Rotation);
    }

    [Fact]
    public void InspectorOrderIsOptionalAndDoesNotChangeMountedSlots()
    {
        var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 3) { Mask = new() };
        var track = new Track(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] };
        Assert.DoesNotContain(nameof(Clip.InspectorOrder), JsonSerializer.Serialize(track));
        var legacy = JsonSerializer.SerializeToElement(track).Deserialize<Track>()!;
        Assert.Null(legacy.InspectorOrder);
        Assert.Null(Assert.Single(legacy.Clips).InspectorOrder);

        var sorted = clip with { InspectorOrder = [new("Mask", clip.Id), new("Content", clip.Id)] };
        var restored = JsonSerializer.SerializeToElement(sorted).Deserialize<Clip>()!;
        Assert.Equal(sorted.InspectorOrder, restored.InspectorOrder);
        Assert.Same(restored.Transform, restored.MountedComponents.First());
        Assert.Same(restored.ComponentStack.Content, restored.MountedComponents.ElementAt(1));
    }

    [Fact]
    public void EmptyHostNeedsAnActiveSourceToProducePicture()
    {
        var clip = new Clip(Guid.NewGuid(), "Empty", ClipKind.Empty, 0, 4);
        var slot = new EffectInstance(Guid.NewGuid(), Guid.Empty) { Role = EffectRole.VisualEffect };
        Assert.False(clip.HasPicture);
        Assert.False((clip with { Effects = [slot] }).HasPicture);
        var attached = slot with { GraphId = Guid.NewGuid() };
        Assert.True((clip with { Effects = [attached] }).HasPicture);
        Assert.False((clip with { Effects = [attached with { Enabled = false }] }).HasPicture);
    }
}
