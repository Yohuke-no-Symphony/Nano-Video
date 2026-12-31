using Avalonia.Controls;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Extensions;

public sealed class DesktopInspectorContext
{
    internal DesktopInspectorContext(InspectorRequest request, Func<string, Control> field, Action<string, InspectorValue> commit)
    {
        Request = request;
        PropertyField = field;
        Commit = commit;
    }

    public InspectorRequest Request { get; }
    public Func<string, Control> PropertyField { get; }
    public Action<string, InspectorValue> Commit { get; }
}
