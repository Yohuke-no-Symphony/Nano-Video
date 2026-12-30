using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Scenes;

internal sealed class TrackGroupRow : ObservableObject
{
    private readonly Action<int> assign;
    private int selectedIndex;

    public TrackGroupRow(int number, string name, string[] choices, int initial, Action<int> assign)
    {
        Number = number.ToString("D2");
        Name = string.IsNullOrWhiteSpace(name) ? UiLanguage.Get("TrackUnnamed") : name;
        Choices = choices;
        selectedIndex = initial;
        this.assign = assign;
    }

    public string Number { get; }
    public string Name { get; }
    public string[] Choices { get; }

    public int SelectedIndex
    {
        get => selectedIndex;
        set
        {
            // The combo box briefly clears its selection as the list recycles rows.
            if (value >= 0 && value < Choices.Length && SetProperty(ref selectedIndex, value))
            {
                assign(value);
            }
        }
    }
}
