using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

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
    [NotifyPropertyChangedFor(nameof(IsNumber), nameof(IsVector))]
    private string type = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Literal))]
    private double? number;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(X), nameof(Y))]
    private Vector2 vector;

    public bool IsVector => Type == "Vector2";
    public string X => Vector.X.ToString("R", CultureInfo.InvariantCulture);
    public string Y => Vector.Y.ToString("R", CultureInfo.InvariantCulture);

    public bool IsNumber => Type == "Number";
    public string Literal => Number?.ToString("R", CultureInfo.InvariantCulture) ?? "";

    public void Refresh(VisualNode input)
    {
        Name = input.Label;
        var port = input.Ports.FirstOrDefault();
        Type = port?.Type ?? "";
        Vector = port?.VectorDefaultValue ?? default;
        Number = IsNumber ? port?.DefaultValue ?? 0 : null;
    }

    public static bool TryNumber(string? text, out double value) =>
        (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) ||
         double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) && double.IsFinite(value);
}
