using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace NanoVideo.Desktop.Workbench;

internal sealed class InspectorValue : ObservableObject
{
    private readonly Func<bool> dragging;
    private string original;
    private string text;

    internal InspectorValue(string text, Action<string> apply, Func<bool> dragging, Action<string>? key = null)
    {
        original = this.text = text;
        this.dragging = dragging;
        Apply = new RelayCommand(() => apply(Text.Trim()));
        if (key is not null)
        {
            AddKey = new RelayCommand(() => key(Text.Trim()));
        }
    }

    public string? TimeRate { get; init; }
    internal bool IsAsset { get; init; }
    internal Action<double>? Number { get; init; }
    internal double Step { get; init; }
    internal double Minimum { get; init; }
    internal double Maximum { get; init; }
    internal double? MixedValue { get; init; }

    public ICommand Apply { get; }
    public ICommand? AddKey { get; }
    public bool Changed => Text != original && !dragging();

    public string Text
    {
        get => text;
        set
        {
            if (SetProperty(ref text, value ?? ""))
            {
                OnPropertyChanged(nameof(Changed));
            }
        }
    }

    internal void Reset() => Text = original;

    internal void Refresh(Func<double> sample)
    {
        if (Text == original)
        {
            Text = original = sample().ToString("R");
        }
    }
}
