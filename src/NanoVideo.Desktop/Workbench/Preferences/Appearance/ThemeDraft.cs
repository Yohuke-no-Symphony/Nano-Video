using NanoVideo.Application.Projects;

namespace NanoVideo.Desktop.Workbench;

internal sealed class ThemeDraft(ThemeSettings saved)
{
    private static readonly ThemeColor[] stops = ThemeColor.Fields
        .Where(field => field.Key.StartsWith("Spectrum", StringComparison.Ordinal)).ToArray();
    private readonly Dictionary<(ThemeColor Color, bool Light), string> changes = [];
    private readonly Dictionary<(ThemeColor Color, bool Light), string> invalid = [];
    private string mode = saved.Mode;

    public static readonly string[] Modes = ["Dark", "Light", "System"];
    public event Action? Changed;
    public bool Light { get; set; }
    public (ThemeColor Color, bool Light)? FirstInvalid => invalid.Count == 0 ? null : invalid.First().Key;

    public int Mode
    {
        get => Math.Max(0, Array.IndexOf(Modes, mode));
        set
        {
            if (value >= 0 && value < Modes.Length && mode != Modes[value])
            {
                mode = Modes[value];
                Changed?.Invoke();
            }
        }
    }

    public int Preset
    {
        get
        {
            var colors = stops.Select(Current).ToArray();
            var index = Array.FindIndex(SpectrumGradient.Presets, preset =>
                preset.SequenceEqual(colors, StringComparer.OrdinalIgnoreCase));
            return index < 0 ? SpectrumGradient.Presets.Length : index;
        }
    }

    public string Current(ThemeColor field) => changes.GetValueOrDefault((field, Light)) ?? field.Read(saved, Light);

    public string Input(ThemeColor field) => invalid.GetValueOrDefault((field, Light)) ?? Current(field);

    public bool Edit(ThemeColor field, string value)
    {
        var key = (field, Light);
        if (!field.Valid(value))
        {
            invalid[key] = value;
            return false;
        }
        invalid.Remove(key);
        if (Current(field) != value)
        {
            changes[key] = value;
            Changed?.Invoke();
        }
        return true;
    }

    public void Reset(string group)
    {
        foreach (var field in ThemeColor.Fields.Where(field => field.Group == group))
        {
            changes[(field, Light)] = field.Default(Light);
            invalid.Remove((field, Light));
        }
        Changed?.Invoke();
    }

    public void SetPreset(int index)
    {
        var preset = SpectrumGradient.Presets[index];
        for (var i = 0; i < stops.Length; i++)
        {
            changes[(stops[i], Light)] = preset[i];
            invalid.Remove((stops[i], Light));
        }
        Changed?.Invoke();
    }

    public ThemeSettings Snapshot(ThemeSettings current)
    {
        if (changes.Count == 0 && saved.Mode == mode)
        {
            return current;
        }
        var result = new ThemeSettings
        {
            Mode = saved.Mode == mode ? current.Mode : mode,
            Dark = new(current.Dark ?? []),
            Light = new(current.Light ?? [])
        };
        foreach (var ((field, light), value) in changes)
        {
            var palette = light ? result.Light : result.Dark;
            if (value.Equals(field.Default(light), StringComparison.OrdinalIgnoreCase))
            {
                palette.Remove(field.Key);
            }
            else
            {
                palette[field.Key] = value;
            }
        }
        return result;
    }

    public UserSettings Build(UserSettings current)
    {
        if (FirstInvalid is { } key)
        {
            throw new InvalidDataException(UiLanguage.Format("Theme.Invalid",
                UiLanguage.Get(key.Light ? "Theme.Light" : "Theme.Dark"), UiLanguage.Get(key.Color.Label)));
        }
        return current with { Theme = Snapshot(current.Theme) };
    }
}
