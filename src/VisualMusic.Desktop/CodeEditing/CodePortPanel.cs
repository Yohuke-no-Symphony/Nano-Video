using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using VisualMusic.Scripting;
using static VisualMusic.Desktop.CodeEditing.CodeUi;

namespace VisualMusic.Desktop.CodeEditing;

internal sealed class CodePortPanel : UserControl
{
    private readonly ComboBox ports = new()
    {
        Name = "ScriptPorts", FontSize = 12, MinHeight = 26, Height = 30,
        HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new(7, 2)
    };
    private readonly TextBox label = Field("名称");
    private readonly TextBox initial = Field("默认");
    private readonly TextBox min = Field("最小");
    private readonly TextBox max = Field("最大");
    private readonly TextBlock identity = Label("");
    private readonly TextBlock error = Label("", CodeUi.Error);
    private readonly Button convert = Button("将当前方法体展开为端口声明");
    private readonly Button save = Button("写入代码", true);
    private readonly Button remove = Button("移除");
    private readonly StackPanel controls;
    private readonly Grid limits;
    private ScriptPort[] definitions = [];
    private ScriptPort? current;
    private string original = "";
    private string kind = "";
    private bool loading;

    internal CodePortPanel()
    {
        label.Name = "PortLabel";
        initial.Name = "PortDefault";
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
        var addInput = Button("+ 数值输入");
        var addSeries = Button("+ 序列输入");
        var addNumber = Button("+ 数值输出");
        var addLayer = Button("+ 图层输出");
        addInput.Name = "AddNumberInput";
        addSeries.Name = "AddSeriesInput";
        ToolTip.SetTip(addSeries, "接收频谱或波形等 float[] 序列，未连接时为空数组");
        controls = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                new Grid
                {
                    ColumnDefinitions = new("*,*"), RowDefinitions = new("Auto,Auto"), ColumnSpacing = 4, RowSpacing = 4,
                    Children = { addInput, At(addSeries, 1), At(addNumber, 0, 1), At(addLayer, 1, 1) }
                },
                ports, identity, label, limits,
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
        foreach (var field in new[] { label, initial, min, max })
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

    internal bool IsDirty => current is not null && (current.Name != label.Text || current.IsNumericInput &&
        (initial.Text != Format(current.DefaultValue) || min.Text != Format(current.Minimum) || max.Text != Format(current.Maximum)));

    internal void Refresh(string source, string nodeKind, ScriptAnalysis analysis)
    {
        loading = true;
        var previous = current?.Id;
        definitions = analysis.Ports;
        original = source;
        kind = nodeKind;
        convert.IsVisible = analysis.IsMethodBody;
        controls.IsVisible = !analysis.IsMethodBody;
        ports.ItemsSource = definitions.Select(item =>
        {
            var type = item.Type switch { "Series" => "序列", "Layer" => "图层", _ => "数值" };
            return $"{type}{(item.IsOutput ? "输出" : "输入")}   {item.Name}   ·   {item.Member}";
        }).ToArray();
        var selected = Array.FindIndex(definitions, port => port.Id == previous);
        ports.SelectedIndex = definitions.Length == 0 ? -1 : Math.Max(0, selected);
        Select(ports.SelectedIndex < 0 ? null : definitions[ports.SelectedIndex]);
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
            return ShowError("请填写端口名称。");
        }
        var port = current with { Name = label.Text.Trim() };
        if (current.IsNumericInput)
        {
            if (!TryNumber(initial.Text, out var value))
            {
                return ShowError("请输入有效的默认值。");
            }
            port = port with { DefaultValue = value, Minimum = null, Maximum = null };
            if (!string.IsNullOrWhiteSpace(min.Text) || !string.IsNullOrWhiteSpace(max.Text))
            {
                if (!TryNumber(min.Text, out var minimum) || !TryNumber(max.Text, out var maximum)
                    || minimum > value || value > maximum)
                {
                    return ShowError("请确保最小值 ≤ 默认值 ≤ 最大值。");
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
        error.IsVisible = false;
        identity.IsVisible = label.IsVisible = save.IsVisible = remove.IsVisible = port is not null;
        limits.IsVisible = port?.IsNumericInput == true;
        if (port is not null)
        {
            identity.Text = $"ID   {port.Id}";
            ToolTip.SetTip(identity, identity.Text);
            label.Text = port.Name;
            initial.Text = Format(port.DefaultValue);
            min.Text = Format(port.Minimum);
            max.Text = Format(port.Maximum);
        }
        loading = false;
        DirtyChanged?.Invoke();
    }

    private void Add(bool output, bool layer, bool series = false)
    {
        if (Commit())
        {
            current = null;
            ReplaceRequested?.Invoke(ScriptLanguage.AddPort(original, output, layer, series));
        }
    }

    private bool ShowError(string message)
    {
        error.Text = message;
        error.IsVisible = true;
        return false;
    }

    private static TextBox Field(string hint)
    {
        var value = new TextBox { PlaceholderText = hint, FontSize = 12, Height = 28, MinHeight = 0, Padding = new(5, 2) };
        ToolTip.SetTip(value, hint);
        return value;
    }

    private static string Format(double? number) => number?.ToString("R", CultureInfo.InvariantCulture) ?? "";

    private static bool TryNumber(string? text, out double number) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && double.IsFinite(number);
}
