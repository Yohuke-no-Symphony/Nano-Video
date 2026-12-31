using System.Text.Json;

namespace NanoVideo.Desktop.Rigs;

internal sealed record RigAnimatorState(Guid? Layer, Guid? State, int TransitionIndex, string? Channel, double Time, bool Skeleton)
{
    internal static string Capture(RigAnimatorViewModel model) =>
        JsonSerializer.Serialize(new RigAnimatorState(model.Layer?.Id, model.State?.Id, model.TransitionIndex,
            model.Channel, model.PreviewTime, model.Skeleton));

    internal static void Restore(RigAnimatorViewModel model, string? json)
    {
        if (json is null)
        {
            return;
        }
        try
        {
            if (JsonSerializer.Deserialize<RigAnimatorState>(json) is not { } state)
            {
                return;
            }
            if (model.Draft.Controller is { } animator)
            {
                model.LayerIndex = Array.FindIndex(animator.Layers, l => l.Id == state.Layer);
                model.StateIndex = Array.FindIndex(model.Layer!.States, s => s.Id == state.State);
                model.TransitionIndex = state.TransitionIndex;
            }
            else if (state.Channel is not null)
            {
                model.SelectChannel(state.Channel);
            }
            model.PreviewTime = state.Time;
            model.Skeleton = state.Skeleton;
        }
        catch (JsonException error)
        {
            System.Diagnostics.Trace.TraceWarning(error.Message);
        }
    }
}
