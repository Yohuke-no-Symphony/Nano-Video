using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;
using static NanoVideo.Desktop.CodeEditing.CodeUi;

namespace NanoVideo.Desktop.CodeEditing;

internal sealed partial class CodePortPanel : UserControl
{
    private readonly TextBox initialX = Field("NodeDefault");
    private readonly TextBox initialY = Field("NodeDefault");
    private readonly TextBox initialZ = Field("NodeDefault");
    private readonly VectorEditor vectorDefault;
    private ScriptPort[] definitions = [];
    private ScriptPort? current;
    private string original = "";
    private string kind = "";
    private string? errorId;
    private bool loading;

    public CodePortPanel()
    {
        InitializeComponent();
        initialX.Name = "PortDefaultX";
        initialY.Name = "PortDefaultY";
        initialZ.Name = "PortDefaultZ";
        vectorDefault = new([initialX, initialY, initialZ], .01, ["X", "Y", "Z"]);
        foreach (var axis in vectorDefault.Labels)
        {
            axis.Culture = CultureInfo.InvariantCulture;
        }
        VectorSlot.Content = vectorDefault;
        ExpandBody.Click += (_, _) => ReplaceRequested?.Invoke(ScriptLanguage.ExpandMethodBody(original, kind));
        ScriptPorts.SelectionChanged += (_, _) =>
        {
            if (!loading && ScriptPorts.SelectedIndex >= 0)
            {
                Select(definitions[ScriptPorts.SelectedIndex]);
            }
        };
        WritePort.Click += (_, _) => Commit();
        RemovePort.Click += (_, _) =>
        {
            if (current is not null)
            {
                ReplaceRequested?.Invoke(ScriptLanguage.ChangePort(original, current, remove: true));
            }
        };
        AddNumberInput.Click += (_, _) => Add(false, false);
        AddSeriesInput.Click += (_, _) => Add(false, false, series: true);
        AddNumberOutput.Click += (_, _) => Add(true, false);
        AddLayerOutput.Click += (_, _) => Add(true, true);
        AddVectorInput.Click += (_, _) => Add(false, false, vector: true);
        AddVectorOutput.Click += (_, _) => Add(true, false, vector: true);
        AddVector3Input.Click += (_, _) => Add(false, false, vector: true, vectorDimensions: 3);
        AddVector3Output.Click += (_, _) => Add(true, false, vector: true, vectorDimensions: 3);
        AddVectorUniform.Click += (_, _) =>
        {
            var index = 1;
            while (original.Contains($"offset{index}", StringComparison.Ordinal))
            {
                index++;
            }
            current = null;
            ReplaceRequested?.Invoke($"float2 offset{index};\n{original}");
        };
        foreach (var field in new[] { PortLabel, PortDefault, initialX, initialY, initialZ, PortMinimum, PortMaximum })
        {
            field.TextChanged += (_, _) =>
            {
                if (!loading && current is not null)
                {
                    ScriptPorts.IsEnabled = !IsDirty;
                    DirtyChanged?.Invoke();
                }
            };
        }
    }

    internal event Action<string>? ReplaceRequested;
    internal event Action? DirtyChanged;

    internal bool IsDirty => kind != "Shader" && current is not null && (current.Name != PortLabel.Text ||
        current.IsNumericInput && PortDefault.Text != Format(current.DefaultValue) ||
        current.IsVectorInput && (initialX.Text != Format(current.ComponentDefault?.X) ||
            initialY.Text != Format(current.ComponentDefault?.Y) ||
            current.Type == "Vector3" && initialZ.Text != Format(current.ComponentDefault?.Z)) ||
        (current.IsNumericInput || current.IsVectorInput) &&
            (PortMinimum.Text != Format(current.Minimum) || PortMaximum.Text != Format(current.Maximum)));

    internal void Refresh(string source, string nodeKind, ScriptAnalysis analysis)
    {
        definitions = analysis.Ports;
        original = source;
        kind = nodeKind;
        AddPorts.IsVisible = kind != "Shader";
        AddVectorUniform.IsVisible = kind == "Shader";
        ScriptPorts.IsVisible = definitions.Length != 0;
        ExpandBody.IsVisible = analysis.IsMethodBody;
        ControlsGroup.IsVisible = !analysis.IsMethodBody;
        RefreshLabels();
        Select(ScriptPorts.SelectedIndex < 0 ? null : definitions[ScriptPorts.SelectedIndex]);
    }

    internal void RefreshLabels()
    {
        if (errorId is not null)
        {
            ValidationError.Text = UiLanguage.Get(errorId);
        }
        loading = true;
        ScriptPorts.ItemsSource = definitions.Select(item =>
        {
            if (kind == "Shader")
            {
                return $"float2   {item.Member}";
            }
            var type = item.Type switch
            {
                "Series" => "PortSeries",
                "Layer" => "SequenceLayer",
                "Vector2" => "PortVector",
                "Vector3" => "PortVector3",
                _ => "SequenceValue"
            };
            return UiLanguage.Format(item.IsOutput ? "PortOutput" : "PortInput", UiLanguage.Get(type), item.Name, item.Member);
        }).ToArray();
        var selected = Array.FindIndex(definitions, port => port.Id == current?.Id);
        ScriptPorts.SelectedIndex = definitions.Length == 0 ? -1 : Math.Max(0, selected);
        loading = false;
    }

    internal bool Commit()
    {
        if (current is null || !IsDirty)
        {
            return true;
        }
        if (string.IsNullOrWhiteSpace(PortLabel.Text))
        {
            return ShowError("PortNameRequired");
        }
        var port = current with { Name = PortLabel.Text.Trim() };
        if (current.IsNumericInput || current.IsVectorInput)
        {
            if (!TryNumber(current.IsVectorInput ? initialX.Text : PortDefault.Text, out var value))
            {
                return ShowError("PortInvalidDefault");
            }
            var y = value;
            if (current.IsVectorInput && !TryNumber(initialY.Text, out y))
            {
                return ShowError("PortInvalidDefault");
            }
            var z = value;
            if (current.Type == "Vector3" && !TryNumber(initialZ.Text, out z))
            {
                return ShowError("PortInvalidDefault");
            }
            port = port with
            {
                DefaultValue = current.IsNumericInput ? value : 0,
                VectorDefaultValue = current.Type == "Vector2" ? new(value, y) : null,
                ExtendedDefaultValue = current.Type == "Vector3" ? new(value, y, z) : null,
                Minimum = null, Maximum = null
            };
            if (!string.IsNullOrWhiteSpace(PortMinimum.Text) || !string.IsNullOrWhiteSpace(PortMaximum.Text))
            {
                if (!TryNumber(PortMinimum.Text, out var minimum) || !TryNumber(PortMaximum.Text, out var maximum)
                    || minimum > value || value > maximum || minimum > y || y > maximum || minimum > z || z > maximum)
                {
                    return ShowError("PortInvalidRange");
                }
                port = port with { Minimum = minimum, Maximum = maximum };
            }
        }
        original = ScriptLanguage.ChangePort(original, port);
        Select(port);
        ReplaceRequested?.Invoke(original);
        return true;
    }

    private void Select(ScriptPort? port)
    {
        loading = true;
        current = port;
        ScriptPorts.IsEnabled = true;
        errorId = null;
        ValidationError.IsVisible = false;
        PortId.IsVisible = port is not null && kind != "Shader";
        PortLabel.IsVisible = WritePort.IsVisible = RemovePort.IsVisible = port is not null && kind != "Shader";
        PortDefault.IsVisible = port?.IsNumericInput == true;
        vectorDefault.IsVisible = kind != "Shader" && port?.IsVectorInput == true;
        initialZ.IsVisible = vectorDefault.Labels[2].IsVisible = port?.Type == "Vector3";
        vectorDefault.ColumnDefinitions[5].Width = initialZ.IsVisible ? GridLength.Star : new GridLength(0);
        Limits.IsVisible = PortDefault.IsVisible || vectorDefault.IsVisible;
        Limits.ColumnDefinitions[0].Width = PortDefault.IsVisible ? GridLength.Star : new GridLength(0);
        if (port is not null)
        {
            PortId.Text = $"ID   {port.Id}";
            ToolTip.SetTip(PortId, PortId.Text);
            PortLabel.Text = port.Name;
            PortDefault.Text = Format(port.DefaultValue);
            initialX.Text = Format(port.ComponentDefault?.X);
            initialY.Text = Format(port.ComponentDefault?.Y);
            initialZ.Text = Format(port.ComponentDefault?.Z);
            PortMinimum.Text = Format(port.Minimum);
            PortMaximum.Text = Format(port.Maximum);
            foreach (var axis in vectorDefault.Labels)
            {
                axis.Minimum = port.Minimum ?? double.MinValue;
                axis.Maximum = port.Maximum ?? double.MaxValue;
            }
        }
        loading = false;
        DirtyChanged?.Invoke();
    }

    private void Add(bool output, bool layer, bool series = false, bool vector = false, int vectorDimensions = 2)
    {
        if (Commit())
        {
            current = null;
            ReplaceRequested?.Invoke(ScriptLanguage.AddPort(original, output, layer, series, vector, vectorDimensions));
        }
    }

    private bool ShowError(string messageId)
    {
        errorId = messageId;
        ValidationError.Text = UiLanguage.Get(messageId);
        ValidationError.IsVisible = true;
        return false;
    }

    private static TextBox Field(string hintId)
    {
        var value = new TextBox { FontSize = 12, Height = 28, MinHeight = 0, Padding = new(5, 2) };
        UiLanguage.Bind(value, TextBox.PlaceholderTextProperty, hintId);
        UiLanguage.Bind(value, ToolTip.TipProperty, hintId);
        return value;
    }

    private static string Format(double? number) => number?.ToString("R", CultureInfo.InvariantCulture) ?? "";

    private static bool TryNumber(string? text, out double number) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && double.IsFinite(number);
}
