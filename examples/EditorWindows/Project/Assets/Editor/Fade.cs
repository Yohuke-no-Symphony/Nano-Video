using NanoVideo.Core.Projects;
using NanoVideo.Scripting;

[PropertyDrawer(typeof(ClipTransform), nameof(ClipTransform.Opacity), View = "Opacity.axaml")]
public sealed class Fade : IInspectorEditor
{
    public void Build(InspectorContext ui)
    {
        ui.Default();
        if (ui.Button("fade", "Fade"))
        {
            ui.Set(ui.Property!, .4);
        }
    }
}
