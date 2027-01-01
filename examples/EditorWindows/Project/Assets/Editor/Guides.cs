using System;
using System.Globalization;
using NanoVideo.Scripting;

[EditorWindowMenu("Tools/Guides", Id = "sample.guides", View = "Guides.axaml")]
public sealed class Guides : EditorWindow
{
    private double x = 500;
    private double y = 80;
    private (double X, double Y)? drag;

    public override string SaveLocalState() => FormattableString.Invariant($"{x:R},{y:R}");

    public override void RestoreLocalState(string state)
    {
        var parts = state.Split(',');
        if (parts.Length == 2 && double.TryParse(parts[0], CultureInfo.InvariantCulture, out var a) &&
            double.TryParse(parts[1], CultureInfo.InvariantCulture, out var b))
        {
            (x, y) = (a, b);
        }
    }

    public override void CreateGUI(EditorWindowContext ui)
    {
        if (ui.Button("reset", "Center"))
        {
            (x, y) = (500, 80);
        }
        var pad = ui.Canvas("guides", height: 160);
        if (pad.Event.Kind is "down" or "drag")
        {
            drag = (pad.Event.X, pad.Event.Y);
        }
        if (pad.Event.Kind == "up")
        {
            (x, y) = (pad.Event.X, pad.Event.Y);
            drag = null;
        }
        if (ui.Event.Kind == "cancel")
        {
            drag = null;
        }
        var current = drag ?? (x, y);
        var point = ui.Vector("offset", current.Item1, current.Item2);
        if (ui.Event is { Target: "offset", Kind: "change" })
        {
            (x, y) = point;
        }
        pad.Rect(0, 0, pad.Width, pad.Height, 0xff20252e);
        pad.Line(point.X, 0, point.X, pad.Height, 0xff73d8c1);
        pad.Line(0, point.Y, pad.Width, point.Y, 0xff73d8c1);
        pad.Text(ui.Snapshot.TimelineName, 8, 8, 13, 0xffe1e5e7);
    }
}
