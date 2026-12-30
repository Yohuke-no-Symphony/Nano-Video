namespace NanoVideo.Scripting;

/// <summary>Composes a component or field inspector from declarative controls. Runs only in an authorized worker.</summary>
public interface IInspectorEditor
{
    /// <summary>Declares controls and button actions. Only button clicks can submit edits.</summary>
    void Build(InspectorContext inspector);
}
