using NanoVideo.Core.Projects;
using NanoVideo.Scripting;
using NanoVideo.Timeline;

namespace NanoVideo.Export.Tests;

public sealed class ScriptComponentRulesTests
{
    private static readonly ScriptAsset[] scripts =
    [
        Script("Title", "[RequireComponent(\"TextMotion\")]", "Motion"),
        Script("Another", "[RequireComponent(typeof(TextContent))]", "Motion"),
        Script("Glow", "[RequireComponent(typeof(Title))]"),
        Script("First", "[RequireComponent(typeof(Second))]"),
        Script("Second", "[RequireComponent(typeof(First))]"),
        Script("Independent", ""),
        new(Guid.NewGuid(), "Code", "Motion", """
            using NanoVideo.Core.Scripting;
            [DisallowMultipleComponent, RequireComponent("Transform")]
            public abstract class Motion { }
            """, []) { Path = "Assets/Motion.cs" }
    ];

    private readonly Clip clip = new(Guid.NewGuid(), "Container", ClipKind.Empty, 1, 2);
    private readonly ScriptComponentRules rules;
    private readonly TimelineSequence timeline;
    private readonly ProjectScripts compiled;

    public ScriptComponentRulesTests()
    {
        compiled = ProjectScripts.Compile(scripts);
        Assert.True(compiled.Success, compiled.Message);
        rules = new(compiled.Components.Values);
        timeline = new() { Tracks = [new(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = [clip] }] };
    }

    private static ScriptAsset Script(string name, string attributes, string? parent = null) =>
        new(Guid.NewGuid(), "Code", name, $$"""
            using NanoVideo.Core.Frames;
            using NanoVideo.Core.Projects;
            using NanoVideo.Core.Scripting;
            using NanoVideo.Scripting;
            [AddComponentMenu("{{name}}")]
            {{attributes}}
            public sealed class {{name}}{{(parent is null ? "" : " : " + parent)}}
            {
                [Output("out", "Value")] public double Value { get; private set; }
                public void Evaluate(FrameContext frame, ComponentInputs inputs) => Value = 1;
            }
            """, []) { Path = $"Assets/{name}.cs" };

    [Fact]
    public void RecursiveAttachRespectsInheritedMultiplicityAndProtectsRequiredComponents()
    {
        var glow = new ScriptComponent(Guid.NewGuid(), scripts[2].Id);
        var created = rules.Attach(timeline, clip.Id, glow);
        var host = ClipComponents.GetClip(created, clip.Id);
        Assert.Equal(ClipKind.Text, host.Kind);
        Assert.Equal(EffectRole.TextMotion, Assert.Single(host.Effects).Role);
        Assert.Equal([scripts[0].Id, glow.ScriptId], host.Components.Select(item => item.ScriptId));
        var title = host.Components[0];
        var disabled = rules.Enable(created, host.Id, title.Id, false);
        Assert.NotNull(rules.AttachmentError(disabled, host.Id, scripts[1].Id));
        Assert.Throws<InvalidOperationException>(() => rules.Remove(created, host.Id, title.Id));
        Assert.Throws<InvalidOperationException>(() => rules.Rebind(created, host.Id, title.Id, title.ScriptId, scripts[5].Id));
        Assert.Equal(ClipKind.Empty, clip.Kind);
        Assert.Empty(clip.Components);
        Assert.Null(rules.AttachmentError(timeline, clip.Id, scripts[1].Id));
        Assert.NotNull(rules.AttachmentError(timeline, timeline.Tracks[0].Id, scripts[1].Id));
    }

    [Fact]
    public void ContentReplacementDisablesDependencyTreeUntilExplicitRebindingInOrder()
    {
        var glow = new ScriptComponent(Guid.NewGuid(), scripts[2].Id);
        var created = rules.Attach(timeline, clip.Id, glow);
        var changed = ClipComponents.ReplaceContent(created, clip.Id, new ShapeContent { Shape = new() },
            scripts: compiled.Components.Values);
        var host = ClipComponents.GetClip(changed, clip.Id);
        Assert.All(host.Components, item => Assert.True(item.MissingDependency && !item.Enabled));
        Assert.Throws<InvalidOperationException>(() => rules.Enable(changed, clip.Id, glow.Id, true));
        var restored = ClipComponents.ReplaceContent(changed, clip.Id, new TextContent { Text = new("Title") });
        restored = ClipComponents.Rebind(restored, clip.Id, host.Effects[0].Id);
        restored = rules.Enable(restored, clip.Id, host.Components[0].Id, true);
        restored = rules.Enable(restored, clip.Id, glow.Id, true);
        Assert.Equal(ClipComponents.GetClip(created, clip.Id).Components, ClipComponents.GetClip(restored, clip.Id).Components);
    }

    [Fact]
    public void CyclesAreRejectedBeforeAnyEditAndRepeatableComponentsStillWork()
    {
        Assert.Throws<InvalidOperationException>(() => rules.Attach(timeline, clip.Id, new(Guid.NewGuid(), scripts[3].Id)));
        var created = rules.Attach(timeline, clip.Id, new(Guid.NewGuid(), scripts[5].Id));
        var repeated = rules.Attach(created, clip.Id, new(Guid.NewGuid(), scripts[5].Id));
        Assert.Equal(2, ClipComponents.GetClip(repeated, clip.Id).Components.Length);
        Assert.Empty(ClipComponents.GetClip(timeline, clip.Id).Components);
    }
}
