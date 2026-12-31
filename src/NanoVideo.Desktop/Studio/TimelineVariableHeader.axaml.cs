using Avalonia.Automation;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class TimelineVariableHeader : UserControl
{
    internal TimelineVariableHeader(TimelineVariable variable, string type, Action focus, Action publish, Button menu)
    {
        InitializeComponent();
        TimelineVariableHandle.Tag = TimelineVariableName.Tag = TimelineVariablePublic.Tag = variable.Id;
        TimelineVariableHandle.Command = new RelayCommand(focus);
        TimelineVariableDrag.Source(TimelineVariableHandle, variable);
        TimelineVariableName.Text = variable.Name;
        VariableType.Text = type;
        Published.Kind = variable.IsPublic ? "Eye" : "EyeOff";
        var tip = variable.IsPublic ? "BoardPublic" : "BoardInternal";
        UiLanguage.Bind(TimelineVariablePublic, ToolTip.TipProperty, tip);
        UiLanguage.Bind(TimelineVariablePublic, AutomationProperties.NameProperty, tip);
        TimelineVariablePublic.Command = new RelayCommand(publish);
        Grid.SetColumn(menu, 4);
        Fields.Children.Add(menu);
    }
}
