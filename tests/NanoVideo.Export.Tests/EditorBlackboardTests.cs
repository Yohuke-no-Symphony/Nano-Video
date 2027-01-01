using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Pipeline;
using NanoVideo.Scripting;

namespace NanoVideo.Export.Tests;

public sealed class EditorBlackboardTests
{
    [Fact]
    public async Task WorkerBuildsAReviewedVariableAndBindingWithoutChangingTheSource()
    {
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Publish", """
            using System;
            using NanoVideo.Core.Projects;
            using NanoVideo.Core.Scripting;
            using NanoVideo.Scripting;

            [EditorTool("Test/Publish")]
            public sealed class Publish
            {
                public EditorChangeSet Plan(EditorSnapshot snapshot, EditorSelection selection)
                {
                    var changes = snapshot.CreateChangeSet();
                    var variable = new TimelineVariable(Guid.NewGuid(), "Title", BlackboardKind.String,
                        new() { Text = "Shared" });
                    changes.Blackboard.Add(variable);
                    changes.Blackboard.Bind(variable.Id, new(new(snapshot.Clips[0].Id, "Content")));
                    return changes.Build();
                }
            }
            """, []) { Path = "Assets/Publish.cs" };
        var project = Source() with { Scripts = [script] };
        var snapshot = EditorSnapshot.From(project, 1);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(project.Scripts);
        var result = await worker.PlanAsync(script.Id, snapshot, new(), TimeSpan.FromSeconds(15), true);
        Assert.True(result.Success, string.Join(", ", result.Diagnostics.Select(d => d.Message)));
        var proposed = Assert.IsType<EditorChangeSet>(result.Changes);
        Assert.True(proposed.HasTimelineChanges);
        var plan = EditorToolPlan.Preview(project, 1, proposed);
        Assert.Empty(project.Sequence.Blackboard.Variables);
        Assert.Equal("Shared", BlackboardResolver.Apply(plan.After).Sequence.Tracks[0].Clips[0].Text!.Content);
        var applied = plan.Apply(project, 1);
        var variable = Assert.Single(applied.Sequence.Blackboard.Variables);
        var binding = Assert.Single(applied.Sequence.Blackboard.Bindings);
        Assert.Equal(variable.Id, binding.VariableId);
        var next = EditorSnapshot.From(applied, 2);
        Assert.Equal(binding.Address, Assert.Single(next.VariableBindings).Address);
        var illegal = EditorChangeSet.Empty(next) with { TextChanges = [new(next.Clips[0].Id, "Hidden")] };
        Assert.Throws<InvalidDataException>(() => EditorToolPlan.Preview(applied, 2, illegal));
        var edit = next.CreateChangeSet();
        edit.Blackboard.Unbind(variable.Id, binding.Address);
        edit.Blackboard.Remove(variable.Id);
        var reset = EditorToolPlan.Preview(applied, 2, edit.Build()).Apply(applied, 2);
        Assert.Empty(reset.Sequence.Blackboard.Variables);
        Assert.Equal("Original", reset.Sequence.Tracks[0].Clips[0].Text!.Content);
    }

    [Fact]
    public void PublicInputEditsStayLocalAndSnapshotCollectionsCannotMutateTheProject()
    {
        var variable = new TimelineVariable(Guid.NewGuid(), "Mode", BlackboardKind.Enum, new() { Value = 0 })
        {
            Choices = ["A", "B"]
        };
        var hidden = variable with { Id = Guid.NewGuid(), Name = "Internal", IsPublic = false };
        var source = Source();
        var child = source with { Sequence = source.Sequence with { Blackboard = new() { Variables = [variable, hidden] } } };
        var first = new Clip(Guid.NewGuid(), "First", ClipKind.Composition, 0, 1) { CompositionId = child.TimelineId };
        var second = first with { Id = Guid.NewGuid(), Start = 1 };
        var root = TimelineFiles.Create(child, "Parent") with
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Titles", TrackKind.Standard) { Clips = [first, second] }] }
        };
        var snapshot = EditorSnapshot.From(root, 7);
        var input = Assert.Single(snapshot.Clips[0].Inputs);
        input.Choices[0] = "Changed";
        Assert.Equal("A", variable.Choices[0]);
        var builder = snapshot.CreateChangeSet();
        builder.Blackboard.SetInput(first.Id, input.Id, new() { Value = 1 });
        var changes = builder.Build();
        var plan = EditorToolPlan.Preview(root, 7, changes);
        Assert.Throws<InvalidOperationException>(() => plan.Apply(root, 8));
        var applied = plan.Apply(root, 7);
        var updated = EditorSnapshot.From(applied, 8);
        Assert.Equal(1, updated.Clips[0].BlackboardInputs[input.Id].Value!.Value.X);
        Assert.Empty(updated.Clips[1].BlackboardInputs);
        Assert.Empty(first.BlackboardInputs);
        var restore = updated.CreateChangeSet();
        restore.Blackboard.SetInput(first.Id, input.Id, null);
        var restored = EditorToolPlan.Preview(applied, 8, restore.Build()).Apply(applied, 8);
        Assert.Empty(restored.Sequence.Tracks[0].Clips[0].BlackboardInputs);
        var edit = Assert.Single(changes.BlackboardEdits);
        foreach (var bad in new[]
        {
            edit with { VariableId = hidden.Id },
            edit with { Value = new() { Value = 2 } },
            edit with { Value = new() { Text = "A" } },
            edit with { ClipId = Guid.NewGuid() }
        })
        {
            Assert.Throws<InvalidDataException>(() => EditorToolPlan.Preview(root, 7, changes with { BlackboardEdits = [bad] }));
        }
        var crossScope = changes with { AssetEdits = [new(EditorAssetOperation.Delete, Guid.NewGuid())] };
        Assert.False(crossScope.IsValidFor(snapshot));
    }

    [Fact]
    public void BoundFieldsRespectTrackLocksAndRetainTheirSourceValuesAfterReview()
    {
        var project = Source();
        var row = project.Sequence.Tracks[0];
        var target = new CompositionAddress(new(row.Clips[0].Id, "Opacity"));
        var variable = new TimelineVariable(Guid.NewGuid(), "Fade", BlackboardKind.Number, new() { Value = .3 });
        var builder = EditorSnapshot.From(project, 2).CreateChangeSet();
        builder.Blackboard.Add(variable);
        builder.Blackboard.Bind(variable.Id, target);
        builder.Blackboard.Update(variable with { Name = "Alpha" });
        var locked = project with { Sequence = project.Sequence with { Tracks = [row with { Locked = true }] } };
        var changes = builder.Build();
        Assert.Throws<InvalidOperationException>(() => EditorToolPlan.Preview(locked, 2, changes));
        var plan = EditorToolPlan.Preview(project, 2, changes);
        var edited = plan.Apply(project, 2);
        Assert.Equal("Alpha", edited.Sequence.Blackboard.Bound(target.Target)!.Name);
        Assert.Equal(.3, BlackboardResolver.Apply(edited).Sequence.Tracks[0].Clips[0].Transform.Opacity);
        Assert.Equal(1, edited.Sequence.Tracks[0].Clips[0].Transform.Opacity);
        var stale = EditorSnapshot.From(edited, 3).CreateChangeSet();
        stale.Blackboard.Unbind(Guid.NewGuid(), target);
        Assert.Throws<InvalidDataException>(() => EditorToolPlan.Preview(edited, 3, stale.Build()));
    }

    private static ProjectDocument Source()
    {
        var title = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 1) { Text = new("Original") };
        var track = new Track(Guid.NewGuid(), "Titles", TrackKind.Standard) { Clips = [title] };
        return TimelineFiles.Prepare(new("Test.nvproj", new("Test", 160, 90, new(30))
        {
            Sequence = new() { Tracks = [track] }
        })).Document;
    }
}
