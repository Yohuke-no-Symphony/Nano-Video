using Avalonia.Controls;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Studio;

internal sealed record InspectorFieldLayout(Dictionary<string, InspectorControl> Controls,
    IReadOnlyList<string> Order, Action<Panel, string> DrawCommands);
