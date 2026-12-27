using Avalonia.Controls;
using Dock.Controls.DeferredContentControl;
using Dock.Model.Mvvm.Controls;

namespace VisualMusic.Desktop.Workbench;

internal sealed class WorkbenchTool : Tool, IDeferredContentPresentation
{
    public WorkbenchTool(WorkbenchPanel panel)
    {
        Panel = panel;
        Id = panel.ToString();
        Title = panel switch
        {
            WorkbenchPanel.Assets => "素材库",
            WorkbenchPanel.Library => "模板与节点组",
            WorkbenchPanel.Preview => "预览",
            WorkbenchPanel.Graph => "节点图",
            WorkbenchPanel.Code => "代码编辑器",
            WorkbenchPanel.Properties => "属性",
            WorkbenchPanel.Timeline => "时间线",
            _ => throw new ArgumentOutOfRangeException(nameof(panel))
        };
        CanClose = true;
        CanPin = false;
        CanFloat = true;
        CanDockAsDocument = false;
    }

    public WorkbenchPanel Panel { get; }
    public bool DeferContentPresentation => false;
    public ContentControl Body { get; } = new()
    {
        HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Stretch
    };
}
