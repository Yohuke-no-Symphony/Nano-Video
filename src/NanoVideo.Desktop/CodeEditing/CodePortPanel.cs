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

internal sealed class CodePortPanel : UserControl
{
    private readonly ComboBox ports = new()
    {
        Name = "ScriptPorts", FontSize = 12, MinHeight = 26, Height = 30,
        HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new(7, 2),
        ItemTemplate = new FuncDataTemplate<string>((text, _) =>
        {
            var caption = Label(text, CodeUi.Text);
            ToolTip.SetTip(caption, text);
            return caption;
        })
    };
    private readonly TextBox label = Field("SequenceName");
    private readonly TextBox initial = Field("NodeDefault");
    private readonly TextBox initialX = Field("NodeDefault");
    private readonly TextBox initialY = Field("NodeDefault");
    private readonly TextBox initialZ = Field("NodeDefault");
    private readonly TextBox min = Field("PortMinimum");
    private readonly TextBox max = Field("PortMaximum");
    private readonly TextBlock identity = Label("");
    private readonly TextBlock error = Label("", CodeUi.Error);
    private readonly Button convert = Button("PortExpandBody");
    private readonly Button save = Button("PortWrite", true);
    private readonly Button remove = Button("Remove");
    private readonly StackPanel controls;
    private readonly Grid addPorts;
    private readonly Button addUniform = Button("PortAddVectorInput");
    private readonly VectorEditor vectorDefault;
    private readonly Grid limits;
    private ScriptPort[] definitions = [];
    private ScriptPort? current;
    private string original = "";
    private string kind = "";
    private string? errorId;
    private bool loading;

    internal CodePortPanel()
    {
        label.Name = "PortLabel";
        initial.Name = "PortDefault";
        initialX.Name = "PortDefaultX";
        initialY.Name = "PortDefaultY";
        initialZ.Name = "PortDefaultZ";
        vectorDefault = new([initialX, initialY, initialZ], .01, ["X", "Y", "Z"]);
        foreach (var axis in vectorDefault.Labels)
        {
            axis.Culture = CultureInfo.InvariantCulture;
        }
        min.Name = "PortMinimum";
        max.Name = "PortMaximum";
        save.Name = "WritePort";
        convert.Name = "ExpandBody";
        error.TextWrapping = TextWrapping.Wrap;
        error.TextTrimming = TextTrimming.None;
        error.IsVisible = false;
        limits = new()
        {
            ColumnDefinitions = new("*,*,*"), ColumnSpacing = 4,
            Children = { initial, At(min, 1), At(max, 2) }
        };
        var addInput = Button("PortAddNumberInput");
        var addSeries = Button("PortAddSeriesInput");
        var addNumber = Button("PortAddNumberOutput");
        var addLayer = Button("PortAddLayerOutput");
        var addVectorInput = Button("PortAddVectorInput");
        var addVectorOutput = Button("PortAddVectorOutput");
        var addTripleInput = Button("PortAddVector3Input");
        var addTripleOutput = Button("PortAddVector3Output");
        addTripleInput.Name = "AddVector3Input";
        addTripleOutput.Name = "AddVector3Output";
        addVectorInput.Name = "AddVectorInput";
        addVectorOutput.Name = "AddVectorOutput";
        addUniform.Name = "AddVectorUniform";
        addInput.Name = "AddNumberInput";
        addSeries.Name = "AddSeriesInput";
        UiLanguage.Bind(addSeries, ToolTip.TipProperty, "PortSeriesTip");
        addPorts = new()
        {
            ColumnDefinitions = new("*,*"), RowDefinitions = new("Auto,Auto,Auto,Auto"), ColumnSpacing = 4, RowSpacing = 4,
            Children =
            {
                addInput, At(addNumber, 1), At(addVectorInput, 0, 1), At(addVectorOutput, 1, 1),
                At(addTripleInput, 0, 2), At(addTripleOutput, 1, 2), At(addSeries, 0, 3), At(addLayer, 1, 3)
            }
        };
        foreach (var button in addPorts.Children.OfType<Button>())
        {
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
        }
        addUniform.HorizontalAlignment = HorizontalAlignment.Stretch;
        controls = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                addPorts, addUniform, ports, identity, label, vectorDefault, limits,
                new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6, Children = { save, At(remove, 1) } }
            }
        };
        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(10), Spacing = 8,
                Children = { convert, controls, error }
            }
        };
        Background = CodeUi.Surface;
        Width = 238;
        convert.Click += (_, _) => ReplaceRequested?.Invoke(ScriptLanguage.ExpandMethodBody(original, kind));
        ports.SelectionChanged += (_, _) =>
        {
            if (!loading && ports.SelectedIndex >= 0)
            {
                Select(definitions[ports.SelectedIndex]);
            }
        };
        save.Click += (_, _) => Commit();
        remove.Click += (_, _) =>
        {
            if (current is not null)
            {
                ReplaceRequested?.Invoke(ScriptLanguage.ChangePort(original, current, remove: true));
            }
        };
        addInput.Click += (_, _) => Add(false, false);
        addSeries.Click += (_, _) => Add(false, false, series: true);
        addNumber.Click += (_, _) => Add(true, false);
        addLayer.Click += (_, _) => Add(true, true);
        addVectorInput.Click += (_, _) => Add(false, false, vector: true);
        addVectorOutput.Click += (_, _) => Add(true, false, vector: true);
        addTripleInput.Click += (_, _) => Add(false, false, vector: true, vectorDimensions: 3);
        addTripleOutput.Click += (_, _) => Add(true, false, vector: true, vectorDimensions: 3);
        addUniform.Click += (_, _) =>
        {
            var index = 1;
            while (original.Contains($"offset{index}", StringComparison.Ordinal))
            {
                index++;
            }
            current = null;
            ReplaceRequested?.Invoke($"float2 offset{index};\n{original}");
        };
        foreach (var field in new[] { label, initial, initialX, initialY, initialZ, min, max })
        {
            field.TextChanged += (_, _) =>
            {
                if (!loading && current is not null)
                {
                    ports.IsEnabled = !IsDirty;
                    DirtyChanged?.Invoke();
                }
            };
        }
    }

    internal event Action<string>? ReplaceRequested;
    internal event Action? DirtyChanged;

    internal bool IsDirty => kind != "Shader" && current is not null && (current.Name != label.Text ||
        current.IsNumericInput && initial.Text != Format(current.DefaultValue) ||
        current.IsVectorInput && (initialX.Text != Format(current.ComponentDefault?.X) ||
            initialY.Text != Format(current.ComponentDefault?.Y) ||
            current.Type == "Vector3" && initialZ.Text != Format(current.ComponentDefault?.Z)) ||
        (current.IsNumericInput || current.IsVectorInput) &&
            (min.Text != Format(current.Minimum) || max.Text != Format(current.Maximum)));

    internal void Refresh(string source, string nodeKind, ScriptAnalysis analysis)
    {
        definitions = analysis.Ports;
        original = source;
        kind = nodeKind;
        addPorts.IsVisible = kind != "Shader";
        addUniform.IsVisible = kind == "Shader";
        ports.IsVisible = definitions.Length != 0;
        convert.IsVisible = analysis.IsMethodBody;
        controls.IsVisible = !analysis.IsMethodBody;
        RefreshLabels();
        Select(ports.SelectedIndex < 0 ? null : definitions[ports.SelectedIndex]);
    }

    internal void RefreshLabels()
    {
        if (errorId is not null)
        {
            error.Text = UiLanguage.Get(errorId);
        }
        loading = true;
        ports.ItemsSource = definitions.Select(item =>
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
        ports.SelectedIndex = definitions.Length == 0 ? -1 : Math.Max(0, selected);
        loading = false;
    }

    internal bool Commit()
    {
        if (current is null || !IsDirty)
        {
            return true;
        }
        if (string.IsNullOrWhiteSpace(label.Text))
        {
            return ShowError("PortNameRequired");
        }
        var port = current with { Name = label.Text.Trim() };
        if (current.IsNumericInput || current.IsVectorInput)
        {
            if (!TryNumber(current.IsVectorInput ? initialX.Text : initial.Text, out var value))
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
            if (!string.IsNullOrWhiteSpace(min.Text) || !string.IsNullOrWhiteSpace(max.Text))
            {
                if (!TryNumber(min.Text, out var minimum) || !TryNumber(max.Text, out var maximum)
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
        ports.IsEnabled = true;
        errorId = null;
        error.IsVisible = false;
        identity.IsVisible = port is not null && kind != "Shader";
        label.IsVisible = save.IsVisible = remove.IsVisible = port is not null && kind != "Shader";
        initial.IsVisible = port?.IsNumericInput == true;
        vectorDefault.IsVisible = kind != "Shader" && port?.IsVectorInput == true;
        initialZ.IsVisible = vectorDefault.Labels[2].IsVisible = port?.Type == "Vector3";
        vectorDefault.ColumnDefinitions[5].Width = initialZ.IsVisible ? GridLength.Star : new GridLength(0);
        limits.IsVisible = initial.IsVisible || vectorDefault.IsVisible;
        limits.ColumnDefinitions[0].Width = initial.IsVisible ? GridLength.Star : new GridLength(0);
        if (port is not null)
        {
            identity.Text = $"ID   {port.Id}";
            ToolTip.SetTip(identity, identity.Text);
            label.Text = port.Name;
            initial.Text = Format(port.DefaultValue);
            initialX.Text = Format(port.ComponentDefault?.X);
            initialY.Text = Format(port.ComponentDefault?.Y);
            initialZ.Text = Format(port.ComponentDefault?.Z);
            min.Text = Format(port.Minimum);
            max.Text = Format(port.Maximum);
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
        error.Text = UiLanguage.Get(messageId);
        error.IsVisible = true;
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
