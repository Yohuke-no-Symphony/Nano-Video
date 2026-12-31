using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed class RigParameterEditorViewModel : ObservableObject
{
    private readonly RigParameter parameter;
    private readonly DriverSource[] blackboard;
    private readonly DriverSource[] outputs;
    private readonly Action<RigParameterBinding?> change;
    private readonly Func<double> clock;
    private readonly bool orphan;
    private RigParameterBinding? binding;
    private RigParameterSource? pending;
    private int keyIndex;
    private double? current;

    internal RigParameterEditorViewModel(RigParameter parameter, RigParameterBinding? binding, DriverSource[] blackboard,
        DriverSource[] outputs, Func<double> clock, Action<RigParameterBinding?> change, bool orphan = false)
    {
        this.parameter = parameter;
        this.binding = binding;
        this.blackboard = blackboard;
        this.outputs = outputs;
        this.change = change;
        this.clock = clock;
        this.orphan = orphan;
        keyIndex = Math.Max(0, Array.FindLastIndex(Keys, k => k.Time <= clock()));
        Reset = new(() => Update(null));
        InsertKey = new(Add);
        DeleteKey = new(Remove);
    }

    public FrameRate? FrameRate { get; init; }
    public RelayCommand Reset { get; }
    public RelayCommand InsertKey { get; }
    public RelayCommand DeleteKey { get; }
    public string Title => current is { } value ? $"{parameter.Name} · {value:0.###}" : parameter.Name;
    public bool CanEdit => !orphan;
    public bool CanReset => binding is not null || pending is not null;
    public bool Integer => parameter.Kind != RigParameterKind.Float;
    public double Step => Integer ? 1 : .01;
    public double Minimum => parameter.Kind switch
    {
        RigParameterKind.Float => double.MinValue,
        RigParameterKind.Int => int.MinValue,
        _ => 0
    };
    public double Maximum => parameter.Kind switch
    {
        RigParameterKind.Float => double.MaxValue,
        RigParameterKind.Int => int.MaxValue,
        _ => 1
    };

    private RigParameterSource? Source => pending ?? binding?.Source;
    private DriverSource[] Sources => Source == RigParameterSource.Component ? outputs : blackboard;
    private Keyframe[] Keys => binding?.Keys ?? [];
    private Keyframe? Selected => Keys.ElementAtOrDefault(keyIndex);
    public string[] Modes => [UiLanguage.Get("RigInput.Inherit"),
        .. Enum.GetNames<RigParameterSource>().Select(s => UiLanguage.Get("RigInput." + s))];
    public string[] Choices => [.. Sources.Select(s => s.Label)];
    public bool External => Source is RigParameterSource.Blackboard or RigParameterSource.Component;
    public bool ShowValue => !orphan && Source != RigParameterSource.Blackboard;
    public bool EditableValue => Source is not null && pending is null;
    public bool Curve => Source == RigParameterSource.Curve;
    public string ValueLabel => UiLanguage.Get(Source is RigParameterSource.Component or RigParameterSource.Curve
        ? "RigInput.Fallback" : "RigInput.Value");
    public string[] KeyNames => [.. Keys.Select((k, i) => $"{i + 1} · {k.Time.Format()}")];
    public string[] Interpolations => [.. Enum.GetNames<InterpolationKind>().Select(s => UiLanguage.Get("Interpolation" + s))];
    public bool HasKey => Curve && Selected is not null;
    public bool Interpolated => HasKey && !Integer;
    public bool CanAdd => Curve && !Keys.Any(k => Math.Abs(k.Time - clock()) < 1e-8);
    public string Diagnostic => orphan ? UiLanguage.Get("RigInput.Orphan") :
        pending is not null ? UiLanguage.Get("RigInput.Unbound") :
        External && TargetIndex < 0 ? UiLanguage.Format("RigInput.Missing", $"{binding?.SourceId} {binding?.Output}") :
        !parameter.Accepts(Value) || Keys.Any(k => !parameter.Accepts(k.Value)) ? UiLanguage.Get("RigInput.Invalid") : "";
    public bool HasDiagnostic => Diagnostic.Length > 0;

    public int ModeIndex
    {
        get => Source is { } source ? (int)source + 1 : 0;
        set
        {
            if (orphan || value == ModeIndex || value < 0 || value >= Modes.Length)
            {
                return;
            }
            if (value == 0)
            {
                Update(null);
                return;
            }
            var source = (RigParameterSource)(value - 1);
            var next = new RigParameterBinding(parameter.Id, source, Value) { Keys = Keys };
            if (source is RigParameterSource.Blackboard or RigParameterSource.Component)
            {
                var choices = source == RigParameterSource.Blackboard ? blackboard : outputs;
                if (choices.Length == 0)
                {
                    // Do not write a broken reference just because no compatible fields are available.
                    pending = source;
                    OnPropertyChanged(string.Empty);
                    return;
                }
                next = Bind(next, choices[0]);
            }
            Update(next);
        }
    }

    public int TargetIndex
    {
        get => !External || binding is null ? -1 :
            Array.FindIndex(Sources, s => s.ControllerId == binding.SourceId && s.Output == binding.Output);
        set
        {
            if (External && binding is not null && value != TargetIndex && (uint)value < Sources.Length)
            {
                Update(Bind(binding, Sources[value]));
            }
        }
    }

    private static RigParameterBinding Bind(RigParameterBinding value, DriverSource source) =>
        value with { SourceId = source.ControllerId!.Value, Output = source.Output };

    public double Value
    {
        get => binding?.Value ?? parameter.DefaultValue;
        set
        {
            if (binding is not null && value != Value && parameter.Accepts(value))
            {
                Update(binding with { Value = value });
            }
        }
    }

    public int KeyIndex
    {
        get => HasKey ? keyIndex : -1;
        set
        {
            if ((uint)value < Keys.Length && value != keyIndex)
            {
                keyIndex = value;
                RefreshKey();
            }
        }
    }

    public double KeyTime
    {
        get => Selected?.Time ?? 0;
        set
        {
            if (Selected is { } key && value != key.Time)
            {
                if (value < 0 || !double.IsFinite(value) || Keys.Any(k => k != key && Math.Abs(k.Time - value) < 1e-8))
                {
                    OnPropertyChanged();
                    return;
                }
                Replace(key with { Time = value });
            }
        }
    }

    public double KeyValue
    {
        get => Selected?.Value ?? 0;
        set
        {
            if (Selected is { } key && key.Value != value && parameter.Accepts(value))
            {
                Replace(key with { Value = value });
            }
        }
    }

    public int InterpolationIndex
    {
        get => (int)(Selected?.Interpolation ?? InterpolationKind.Linear);
        set
        {
            if (Selected is { } key && Interpolated && InterpolationIndex != value && Enum.IsDefined((InterpolationKind)value))
            {
                Replace(key with { Interpolation = (InterpolationKind)value });
            }
        }
    }

    private void Add()
    {
        if (!CanAdd || binding is null)
        {
            return;
        }
        var time = clock();
        var value = Keys.Length == 0 || time < Keys[0].Time ? Value : Integer
            ? Keys.Last(k => k.Time <= time).Value : new AnimationCurve("", Keys).Evaluate(time);
        var next = new Keyframe(time, value) { Interpolation = Integer ? InterpolationKind.Step : InterpolationKind.Linear };
        SaveKeys([.. Keys, next], next);
    }

    private void Remove()
    {
        if (HasKey)
        {
            SaveKeys([.. Keys.Where((_, i) => i != keyIndex)], null);
        }
    }

    private void Replace(Keyframe next) => SaveKeys([.. Keys.Select((k, i) => i == keyIndex ? next : k)], next);

    private void SaveKeys(Keyframe[] keys, Keyframe? selected)
    {
        Array.Sort(keys, (a, b) => a.Time.CompareTo(b.Time));
        keyIndex = selected is null ? Math.Max(0, Math.Min(keyIndex, keys.Length - 1)) : Array.IndexOf(keys, selected);
        Update(binding! with { Keys = keys });
    }

    private void RefreshKey()
    {
        OnPropertyChanged(nameof(KeyTime));
        OnPropertyChanged(nameof(KeyValue));
        OnPropertyChanged(nameof(InterpolationIndex));
    }

    internal void Refresh(double? value)
    {
        current = value;
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(CanAdd));
    }

    internal void RefreshLanguage() => OnPropertyChanged(string.Empty);

    private void Update(RigParameterBinding? next)
    {
        pending = null;
        var changed = binding != next;
        binding = next;
        OnPropertyChanged(string.Empty);
        if (changed)
        {
            change(next);
        }
    }
}
