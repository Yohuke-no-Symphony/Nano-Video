using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Scenes;

internal sealed class TrackGroupRow : ObservableObject
{
    private int selectedIndex;

    public TrackGroupRow(int number, string name, IReadOnlyList<string> groups, int automatic, int assignment)
    {
        Number = number.ToString("D2");
        Name = string.IsNullOrWhiteSpace(name) ? UiLanguage.Get("TrackUnnamed") : name;
        var label = automatic >= 0 && automatic < groups.Count
            ? UiLanguage.Format("TrackGroupAuto", groups[automatic])
            : UiLanguage.Get("HardwareAuto");
        Choices = [label, .. groups];
        SelectedIndex = assignment + 1;
    }

    public string Number { get; }
    public string Name { get; }
    public string[] Choices { get; }

    public int SelectedIndex
    {
        get => selectedIndex;
        set
        {
            // 列表回收行时 ComboBox 会短暂清空选择。
            if (value >= 0 && value < Choices.Length)
            {
                SetProperty(ref selectedIndex, value);
            }
        }
    }
}
