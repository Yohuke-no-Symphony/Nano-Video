using CommunityToolkit.Mvvm.ComponentModel;

namespace VisualMusic.Desktop.Scenes;

internal sealed class TrackGroupRow : ObservableObject
{
    private int selectedIndex;

    public TrackGroupRow(int number, string name, IReadOnlyList<string> groups, int automatic, int assignment)
    {
        Number = number.ToString("D2");
        Name = string.IsNullOrWhiteSpace(name) ? "未命名轨道" : name;
        var label = automatic >= 0 && automatic < groups.Count ? $"自动 · {groups[automatic]}" : "自动";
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
