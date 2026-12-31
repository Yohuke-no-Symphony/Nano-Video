namespace NanoVideo.Scripting;

/// <summary>Optionally implemented by a CustomEditor. Each visible preview has its own instance, independent of the inspector form.</summary>
public interface IInspectorPreview
{
    /// <summary>Draws one frame and handles the current canvas event. This callback has no editor commands.</summary>
    void Draw(InspectorPreviewContext preview);
}
