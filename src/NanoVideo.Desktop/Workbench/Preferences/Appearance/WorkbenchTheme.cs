using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using NanoVideo.Application.Projects;

namespace NanoVideo.Desktop.Workbench;

// Keep mutable brushes scoped to the application. Picker previews update existing bindings and
// cached pens without replacing each resource or writing transient colors to user settings.
internal sealed class WorkbenchTheme
{
    private readonly App app;
    private readonly Dictionary<(string, double, bool), Pen> pens = [];
    private ResourceDictionary active;
    private event Action? Changed;

    public WorkbenchTheme(App app)
    {
        this.app = app;
        active = UpdateVariant(new(), ThemeVariant.Dark);
        var light = UpdateVariant(new(), ThemeVariant.Light);
        if (app.ActualThemeVariant == ThemeVariant.Light)
        {
            active = light;
        }
        app.ActualThemeVariantChanged += (_, _) => Refresh();
    }

    public void Apply(ThemeSettings theme)
    {
        UpdateVariant(theme, ThemeVariant.Dark);
        UpdateVariant(theme, ThemeVariant.Light);
        app.RequestedThemeVariant = theme.Mode switch
        {
            "Light" => ThemeVariant.Light,
            "System" => ThemeVariant.Default,
            _ => ThemeVariant.Dark
        };
        Refresh();
    }

    private void Refresh()
    {
        var variant = app.ActualThemeVariant == ThemeVariant.Light ? ThemeVariant.Light : ThemeVariant.Dark;
        var next = (ResourceDictionary)app.Resources.ThemeDictionaries[variant];
        if (active != next)
        {
            active = next;
            pens.Clear();
        }
        Changed?.Invoke();
    }

    private ResourceDictionary UpdateVariant(ThemeSettings theme, ThemeVariant variant)
    {
        var light = variant == ThemeVariant.Light;
        var variants = app.Resources.ThemeDictionaries;
        if (!variants.TryGetValue(variant, out var existing) || existing is not ResourceDictionary brushes)
        {
            brushes = new();
            variants[variant] = brushes;
        }

        void Set(string name, Color value)
        {
            if (brushes.TryGetValue(name, out var previous) && previous is SolidColorBrush brush)
            {
                brush.Color = value;
            }
            else
            {
                brushes[name] = new SolidColorBrush(value);
            }
        }

        Color Read(string name) => ((SolidColorBrush)brushes["Workbench" + name]!).Color;
        foreach (var field in ThemeColor.Fields)
        {
            Set("Workbench" + field.Key, Color.Parse(field.Read(theme, light)));
        }

        var accent = Read("Accent");
        var surface = Read("Surface");
        var section = Read("Section");
        var text = Read("Text");
        var border = Read("Border");
        var foreground = (accent.R * 299 + accent.G * 587 + accent.B * 114) >= 152000
            ? Color.FromRgb(17, 40, 34) : Colors.White;
        Set("WorkbenchOnAccent", foreground);
        Set("WorkbenchTransition", Blend(section, Read("Warning"), .28));
        Set("WorkbenchSelection", Blend(surface, accent, .18));
        Set("WorkbenchListSelection", Read("Selection"));
        Set("WorkbenchListOutline", Blend(surface, accent, .58));
        Set("WorkbenchHover", Blend(surface, accent, .11));
        Set("WorkbenchListHover", Read("Hover"));
        Set("WorkbenchMenuPressed", Blend(surface, accent, .29));
        Set("WorkbenchAccentHover", Blend(accent, foreground, .09));
        Set("WorkbenchAccentPressed", Blend(accent, foreground, .17));
        Set("WorkbenchMarquee", Color.FromArgb(46, accent.R, accent.G, accent.B));
        Set("WorkbenchGroupShade", Color.FromArgb(24, accent.R, accent.G, accent.B));
        Set("WorkbenchTool", Blend(text, Read("Muted"), .45));
        Set("WorkbenchButton", section);
        Set("WorkbenchButtonBorder", Blend(border, text, .11));
        Set("WorkbenchField", light ? surface : Blend(Read("Background"), Colors.Black, .15));
        Set("WorkbenchFieldBorder", Blend(border, text, .09));
        Set("SettingsSecondary", Read("Muted"));
        Set("TreeViewItemBackgroundSelected", Read("Selection"));
        Set("TreeViewItemBackgroundSelectedPointerOver", Read("MenuPressed"));
        Set("TreeViewItemBackgroundSelectedPressed", Read("MenuPressed"));
        if (!brushes.TryGetValue("SystemAccentColor", out var current) || !accent.Equals(current))
        {
            brushes["SystemAccentColor"] = accent;
        }
        if (app.Styles.OfType<FluentTheme>().FirstOrDefault() is { } fluent &&
            fluent.Palettes.TryGetValue(variant, out var palette))
        {
            palette.Accent = accent;
            palette.BaseHigh = text;
        }

        var low = Read("SpectrumLow");
        var middle = Read("SpectrumMid");
        var high = Read("SpectrumHigh");
        if (!brushes.TryGetValue("WorkbenchSpectrum", out var stored) ||
            stored is not SpectrumGradient gradient || !gradient.Matches(low, middle, high))
        {
            brushes["WorkbenchSpectrum"] = new SpectrumGradient(low, middle, high);
        }
        return brushes;
    }

    private static Color Blend(Color background, Color tint, double amount) => Color.FromRgb(
        (byte)double.Lerp(background.R, tint.R, amount),
        (byte)double.Lerp(background.G, tint.G, amount),
        (byte)double.Lerp(background.B, tint.B, amount));

    private static WorkbenchTheme Current => ((App)Avalonia.Application.Current!).Theme;
    public static IBrush Brush(string key) => (IBrush)Current.active[key]!;
    public static SpectrumGradient Spectrum => (SpectrumGradient)Current.active["WorkbenchSpectrum"]!;

    public static Pen Stroke(string key, double thickness = 1, bool dashed = false)
    {
        var theme = Current;
        if (!theme.pens.TryGetValue((key, thickness, dashed), out var pen))
        {
            pen = new Pen((IBrush)theme.active[key]!, thickness, dashed ? new DashStyle([2, 2], 0) : null);
            theme.pens.Add((key, thickness, dashed), pen);
        }
        return pen;
    }

    // Custom drawing and text layouts do not bind to dynamic resources.
    public static void Watch(Control owner, Action? redraw = null)
    {
        redraw ??= owner.InvalidateVisual;
        owner.AttachedToVisualTree += (_, _) =>
        {
            Current.Changed += redraw;
            redraw();
        };
        owner.DetachedFromVisualTree += (_, _) => Current.Changed -= redraw;
    }
}
