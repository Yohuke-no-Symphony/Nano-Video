using Avalonia.Controls;

namespace NanoVideo.Desktop.Workbench;

/// <summary>Resizes the two panes on either side of a dedicated Auto column or row.</summary>
public sealed class WorkbenchSplitter : GridSplitter
{
    static WorkbenchSplitter()
    {
        ResizeDirectionProperty.OverrideDefaultValue<WorkbenchSplitter>(GridResizeDirection.Columns);
        ResizeBehaviorProperty.OverrideDefaultValue<WorkbenchSplitter>(GridResizeBehavior.PreviousAndNext);
    }
}
