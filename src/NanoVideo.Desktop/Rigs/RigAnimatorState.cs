using NanoVideo.Core.Projects;
using System.Text.Json;

namespace NanoVideo.Desktop.Rigs;

internal sealed record RigAnimatorState(Guid? Layer, Guid? State, int TransitionIndex, string? Channel, VideoTime Time, bool Skeleton)
{
    public Guid[] MachinePath { get; init; } = [];
    public double Zoom { get; init; } = 1;
    public double X { get; init; } = 20;
    public double Y { get; init; } = 20;
    public double Left { get; init; } = 198;
    public double Right { get; init; } = 282;

    internal static string Capture(RigAnimatorViewModel model) =>
        JsonSerializer.Serialize(new RigAnimatorState(model.Layer?.Id, model.State?.Id, model.TransitionIndex,
            model.Channel, model.PreviewTime, model.Skeleton)
        {
            MachinePath = model.MachinePath, Zoom = model.GraphZoom, X = model.GraphX, Y = model.GraphY,
            Left = model.SidebarWidth, Right = model.InspectorWidth
        });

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
                model.Navigate(state.MachinePath ?? []);
                model.GraphZoom = Math.Clamp(state.Zoom, .15, 3);
                model.GraphX = state.X;
                model.GraphY = state.Y;
                model.SidebarWidth = state.Left;
                model.InspectorWidth = state.Right;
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
