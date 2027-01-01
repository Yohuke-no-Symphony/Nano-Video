using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using NanoVideo.Application.Projects;
using NanoVideo.Desktop.ColorEditing;
using NanoVideo.Desktop.Studio;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class ThemeSettingsView : UserControl, IDisposable
{
    private readonly List<(string? Section, string Key, Control Target)> fields = [];
    private readonly Dictionary<string, Control> groups = [];
    private readonly Dictionary<ThemeColor, TextBox> inputs = [];
    private readonly ComboBox presets = new();
    private readonly Border spectrum = new() { Height = 22, CornerRadius = new(4) };
    private StudioHost host = null!;
    private ThemeDraft model = null!;
    private bool loading;

    public ThemeSettingsView()
    {
        InitializeComponent();
    }

    public IEnumerable<(string? Section, string Key, Control Target)> SearchFields => fields;
    public event Action? Invalid;

    public Control GroupTarget(string section) => groups[section];

    internal void Initialize(StudioHost host)
    {
        this.host = host;
        model = new(host.Settings.Theme) { Light = Avalonia.Application.Current?.ActualThemeVariant == ThemeVariant.Light };
        ModeSelector.SelectedIndex = model.Mode;
        PaletteSelector.SelectedIndex = model.Light ? 1 : 0;
        fields.Add((null, "Theme.Mode", ModeSelector));
        fields.Add((null, "Theme.Editing", PaletteSelector));
        foreach (var group in ThemeColor.Fields.GroupBy(color => color.Group))
        {
            AddGroup(group);
        }
        Reload();
        model.Changed += Preview;
        ActualThemeVariantChanged += (_, _) => UpdatePalettePreview();
        ModeSelector.SelectionChanged += (_, _) =>
        {
            model.Mode = ModeSelector.SelectedIndex;
            PaletteSelector.SelectedIndex = Avalonia.Application.Current?.ActualThemeVariant == ThemeVariant.Light ? 1 : 0;
        };
        PaletteSelector.SelectionChanged += (_, _) =>
        {
            model.Light = PaletteSelector.SelectedIndex == 1;
            Reload();
        };
    }

    public UserSettings Build(UserSettings settings)
    {
        if (model.FirstInvalid is { } invalid)
        {
            Invalid?.Invoke();
            PaletteSelector.SelectedIndex = invalid.Light ? 1 : 0;
            var field = inputs[invalid.Color];
            Dispatcher.UIThread.Post(() =>
            {
                field.BringIntoView();
                field.Focus();
                field.SelectAll();
            }, DispatcherPriority.Loaded);
        }
        return model.Build(settings);
    }

    public void Dispose()
    {
        model.Changed -= Preview;
        host.EndPreview(model);
    }

    private void Preview() => host.Preview(model);

    private void AddGroup(IGrouping<string, ThemeColor> group)
    {
        var section = "Theme.Group." + group.Key;
        var rows = new StackPanel { Spacing = 6 };
        var header = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
        var title = new SettingsSection { VerticalAlignment = VerticalAlignment.Center };
        UiLanguage.Bind(title, SettingsSection.TitleProperty, section);
        UiLanguage.Bind(title, SettingsSection.HintProperty, "Theme.ResetHint");
        var reset = new Button { Classes = { "flat" }, FontSize = 12, Padding = new(8, 3) };
        UiLanguage.Bind(reset, ContentControl.ContentProperty, "Theme.Reset");
        reset.Click += (_, _) =>
        {
            model.Reset(group.Key);
            Reload();
        };
        Grid.SetColumn(reset, 1);
        header.Children.Add(title);
        header.Children.Add(reset);
        rows.Children.Add(header);
        if (group.Key == "Audio")
        {
            AddPresets(section, rows);
        }
        foreach (var field in group)
        {
            var input = ColorField.Create(model.Input(field), field.Alpha);
            input.PropertyChanged += (_, args) =>
            {
                if (!loading && args.Property == TextBox.TextProperty)
                {
                    var valid = model.Edit(field, input.Text?.Trim() ?? "");
                    input.Classes.Set("invalidColor", !valid);
                    if (valid && group.Key == "Audio")
                    {
                        RefreshSpectrum();
                    }
                }
            };
            inputs.Add(field, input);
            rows.Children.Add(Row(section, field.Label, input));
        }
        // Tree navigation targets the whole group. Keep its heading at the top even on a short window.
        rows.AddHandler(RequestBringIntoViewEvent, (_, args) =>
        {
            if (ReferenceEquals(args.Source, rows) && rows.TranslatePoint(default, Sections) is { } origin)
            {
                ContentScroll.Offset = new(0, origin.Y);
                args.Handled = true;
            }
        });
        groups.Add(section, rows);
        Sections.Children.Add(rows);
    }

    private Grid Row(string section, string label, Control input)
    {
        var row = new Grid { ColumnDefinitions = new("*,185"), ColumnSpacing = 14 };
        var caption = new TextBlock { Classes = { "field" } };
        UiLanguage.Bind(caption, TextBlock.TextProperty, label);
        UiLanguage.Bind(input, AutomationProperties.NameProperty, label);
        Grid.SetColumn(input, 1);
        row.Children.Add(caption);
        row.Children.Add(input);
        fields.Add((section, label, input));
        return row;
    }

    private void AddPresets(string section, StackPanel rows)
    {
        foreach (var key in new[] { "Classic", "Sunset", "Lagoon", "Grayscale", "Custom" })
        {
            var entry = new ComboBoxItem { IsEnabled = key != "Custom" };
            UiLanguage.Bind(entry, ContentControl.ContentProperty, "Theme." + key);
            presets.Items.Add(entry);
        }
        presets.SelectionChanged += (_, _) =>
        {
            var index = presets.SelectedIndex;
            if (!loading && index >= 0 && index < SpectrumGradient.Presets.Length && index != model.Preset)
            {
                model.SetPreset(index);
                Reload();
            }
        };
        rows.Children.Add(Row(section, "Theme.Spectrum", presets));
        rows.Children.Add(spectrum);
    }

    private void Reload()
    {
        loading = true;
        UpdatePalettePreview();
        foreach (var (field, input) in inputs)
        {
            input.Text = model.Input(field);
            input.Classes.Set("invalidColor", !field.Valid(input.Text));
        }
        RefreshSpectrum();
        loading = false;
    }

    private void UpdatePalettePreview()
    {
        var variant = model.Light ? ThemeVariant.Light : ThemeVariant.Dark;
        PalettePreview.RequestedThemeVariant = variant;
        PalettePreview.IsVisible = variant != ActualThemeVariant;
        PreviewDark.IsVisible = !model.Light;
        PreviewLight.IsVisible = model.Light;
    }

    private void RefreshSpectrum()
    {
        presets.SelectedIndex = model.Preset;
        Color Read(string key) => Color.Parse(model.Current(ThemeColor.Fields.Single(item => item.Key == key)));
        var gradient = new SpectrumGradient(Read("SpectrumLow"), Read("SpectrumMid"), Read("SpectrumHigh"));
        var brush = new LinearGradientBrush { StartPoint = RelativePoint.TopLeft, EndPoint = new(1, 0, RelativeUnit.Relative) };
        for (var i = 0; i <= 8; i++)
        {
            brush.GradientStops.Add(new(Color.FromUInt32(gradient[(byte)(i * 255 / 8)]), i / 8d));
        }
        spectrum.Background = brush;
    }
}
