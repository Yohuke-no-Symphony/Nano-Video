using Avalonia.Controls;
using NanoVideo.Desktop.Rigs;

namespace NanoVideo.Desktop.Studio;

internal sealed record RigEditorSession(string Group, Control View, Action Close)
{
    public object? Pending => View.DataContext switch
    {
        RigEditorViewModel { Dirty: true } rig => rig.Draft,
        RigAnimatorViewModel { Dirty: true } motion => motion.Draft,
        _ => null
    };
}
