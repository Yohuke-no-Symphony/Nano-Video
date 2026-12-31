using System.Text.Json;

namespace NanoVideo.Desktop.Rigs;

internal sealed record RigEditorState(Guid BoneId, Guid? SlotId, int VertexIndex, int Mode,
    double Zoom, bool Wireframe, bool Isolate, bool DrawArtwork)
{
    internal static string Capture(RigEditorViewModel model) =>
        JsonSerializer.Serialize(new RigEditorState(model.Bone.Id, model.Slot?.Id, model.VertexIndex,
            model.Mode, model.Zoom, model.Wireframe, model.Isolate, model.DrawArtwork));

    internal static void Restore(RigEditorViewModel model, string? source)
    {
        if (source is null)
        {
            return;
        }
        try
        {
            if (JsonSerializer.Deserialize<RigEditorState>(source) is not { Mode: >= 0 and <= 4, Zoom: >= .1 and <= 32 } state)
            {
                return;
            }
            model.BoneIndex = Array.FindIndex(model.Draft.Bones, bone => bone.Id == state.BoneId);
            model.SlotIndex = Array.FindIndex(model.Draft.Slots, slot => slot.Id == state.SlotId);
            model.VertexIndex = state.VertexIndex;
            model.Mode = state.Mode;
            model.Zoom = state.Zoom;
            model.Wireframe = state.Wireframe;
            model.Isolate = state.Isolate;
            model.DrawArtwork = state.DrawArtwork;
        }
        catch (JsonException error)
        {
            System.Diagnostics.Trace.TraceWarning(error.Message);
        }
    }
}
