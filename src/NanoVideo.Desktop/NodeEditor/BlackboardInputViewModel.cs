using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Core.Graph;

namespace NanoVideo.Desktop.NodeEditor;

internal sealed partial class BlackboardInputViewModel : ObservableObject
{
    public BlackboardInputViewModel(VisualNode input, IReadOnlyList<string> types)
    {
        Id = input.Id;
        Types = types;
        Refresh(input);
    }

    public Guid Id { get; }
    public IReadOnlyList<string> Types { get; }

    [ObservableProperty]
    private string name = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNumber))]
    private string type = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Literal))]
    private double? number;

    public bool IsNumber => Type == "Number";
    public string Literal => Number?.ToString("R", CultureInfo.InvariantCulture) ?? "";

    public void Refresh(VisualNode input)
    {
        Name = input.Label;
        var port = input.Ports.FirstOrDefault();
        Type = port?.Type ?? "";
        Number = IsNumber ? port?.DefaultValue ?? 0 : null;
    }

    public static bool TryNumber(string? text, out double value) =>
        (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) ||
         double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) && double.IsFinite(value);
}
