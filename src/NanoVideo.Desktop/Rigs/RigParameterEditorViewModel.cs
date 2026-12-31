using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed class RigParameterEditorViewModel : ObservableObject
{
    private readonly RigParameter parameter;
    private readonly Func<DriverSource[]> blackboard;
    private readonly Func<DriverSource[]> outputs;
    private readonly Action<RigParameterBinding?> change;
    private readonly Func<double> clock;
    private readonly bool orphan;
    private RigParameterBinding? binding;
    private RigParameterSource? pending;
    private int pendingIndex = -1;
    private int keyIndex;
    private double? current;
    private bool refreshing;
    private string[]? modes;
    private string[]? interpolations;

    internal RigParameterEditorViewModel(RigParameter parameter, RigParameterBinding? binding, Func<DriverSource[]> blackboard,
        Func<DriverSource[]> outputs, Func<double> clock, Action<RigParameterBinding?> change, bool orphan = false)
    {
        this.parameter = parameter;
        this.binding = binding;
        this.blackboard = blackboard;
        this.outputs = outputs;
        this.change = change;
        this.clock = clock;
        this.orphan = orphan;
        keyIndex = Keys.Length == 0 ? 0 : Math.Max(0, KeyAtOrBefore(clock()));
        Reset = new(() => Update(pending is null ? null : binding));
        InsertKey = new(Add);
        DeleteKey = new(Remove);
    }

    public FrameRate? FrameRate { get; init; }
    internal Guid Id => parameter.Id;
    internal Action<bool>? RememberExpansion { get; init; }
    internal RigParameterBinding? Binding => binding;
    public bool Expanded
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                RememberExpansion?.Invoke(value);
                OnPropertyChanged(nameof(ShowDetails));
                OnPropertyChanged(nameof(CanAdd));
            }
        }
    }

    public RelayCommand Reset { get; }
    public RelayCommand InsertKey { get; }
    public RelayCommand DeleteKey { get; }
    public string Title => !Inline && current is { } value ? $"{parameter.Name} · {value:0.###}" : parameter.Name;
    public string ModeLabel => Source is { } source && Enum.IsDefined(source)
        ? UiLanguage.Get("RigInput." + source)
        : UiLanguage.Get("RigInput.Inherit");
    public string Target => TargetIndex is >= 0 and var index ? Sources[index].Label : "";
    public string Summary => Curve ? $"{ModeLabel} · {UiLanguage.Format("EditorToolKeys", Keys.Length)}" :
        Target is { Length: > 0 } target ? $"{ModeLabel} · {target}" : ModeLabel;
    public string Description => $"{parameter.Name}\n{Summary}";
    public bool CanEdit => !orphan;
    public bool CanReset => binding is not null || pending is not null;
    public string ResetLabel => UiLanguage.Get(pending is null ? "RigInput.Reset" : "Cancel");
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
    private DriverSource[] Sources => Source == RigParameterSource.Component ? outputs() : blackboard();
    private Keyframe[] Keys => binding?.Keys ?? [];
    private Keyframe? Selected => Keys.ElementAtOrDefault(keyIndex);
    public string[] Modes => modes ??= [UiLanguage.Get("RigInput.Inherit"),
        .. Enum.GetNames<RigParameterSource>().Select(s => UiLanguage.Get("RigInput." + s))];
    public DriverSource[] Choices => External ? Sources : [];
    public bool External => Source is RigParameterSource.Blackboard or RigParameterSource.Component;
    public bool Inline => !orphan && Source is null or RigParameterSource.Constant;
    public bool ShowDetails => !Inline && Expanded;
    public bool ShowFallback => pending is null && Source is RigParameterSource.Component or RigParameterSource.Curve;
    public bool Curve => Source == RigParameterSource.Curve;
    public string[] KeyNames => [.. Keys.Select((k, i) => $"{i + 1} · {k.Time.Format()}")];
    public string[] Interpolations => interpolations ??= [.. Enum.GetNames<InterpolationKind>().Select(s => UiLanguage.Get("Interpolation" + s))];
    public bool HasKey => Curve && Selected is not null;
    public bool Interpolated => HasKey && !Integer;
    public bool CanAdd
    {
        get
        {
            if (!Curve)
            {
                return false;
            }
            var time = clock();
            var index = KeyAtOrBefore(time);
            return (index < 0 || Math.Abs(Keys[index].Time - time) >= 1e-8) &&
                (index + 1 == Keys.Length || Math.Abs(Keys[index + 1].Time - time) >= 1e-8);
        }
    }

    private int KeyAtOrBefore(double time)
    {
        var keys = Keys;
        var first = 0;
        var last = keys.Length;
        while (first < last)
        {
            var middle = first + (last - first) / 2;
            if (keys[middle].Time <= time)
            {
                first = middle + 1;
            }
            else
            {
                last = middle;
            }
        }
        return first - 1;
    }

    public string Diagnostic
    {
        get
        {
            if (orphan)
            {
                return UiLanguage.Get("RigInput.Orphan");
            }
            if (External)
            {
                var index = TargetIndex;
                if (index < 0)
                {
                    return pending is null ? UiLanguage.Format("RigInput.Missing", $"{binding?.SourceId} {binding?.Output}") :
                        UiLanguage.Get(Sources.Length == 0 ? "RigInput.Unbound" : "RigInput.SelectSource");
                }
                if (Sources[index].ScalarDefault is { } number && !parameter.Accepts(number))
                {
                    var error = UiLanguage.Format("RigInput.InvalidDefault", number,
                        UiLanguage.Get("Animator.Parameter." + parameter.Kind));
                    return pending is null ? error : $"{error}\n{UiLanguage.Get("RigInput.SelectSource")}";
                }
            }
            return Source is { } source && !Enum.IsDefined(source) || !parameter.Accepts(Value) ||
                Keys.Any(k => !parameter.Accepts(k.Value)) ? UiLanguage.Get("RigInput.Invalid") : "";
        }
    }

    private bool Accepts(DriverSource source) => source.ScalarDefault is not { } number || parameter.Accepts(number);
    public bool HasDiagnostic => Diagnostic.Length > 0;

    public int ModeIndex
    {
        get => Source is { } source ? (int)source + 1 : 0;
        set
        {
            if (refreshing || orphan || value == ModeIndex || value < 0 || value >= Modes.Length)
            {
                return;
            }
            if (value == 0)
            {
                Update(null);
                return;
            }
            var source = (RigParameterSource)(value - 1);
            if (pending is not null && binding?.Source == source)
            {
                Update(binding);
                return;
            }
            var next = new RigParameterBinding(parameter.Id, source, Value) { Keys = Keys };
            if (source is RigParameterSource.Blackboard or RigParameterSource.Component)
            {
                var choices = source == RigParameterSource.Blackboard ? blackboard() : outputs();
                if (choices.Length != 1 || !Accepts(choices[0]))
                {
                    Defer(source, choices.Length == 1 ? 0 : -1);
                    return;
                }
                next = Bind(next, choices[0]);
            }
            Update(next);
        }
    }

    public int TargetIndex
    {
        get => pending is not null ? pendingIndex : !External || binding is null ? -1 :
            Array.FindIndex(Sources, s => s.ControllerId == binding.SourceId && s.Output == binding.Output);
        set
        {
            if (!refreshing && !orphan && External && Source is { } source && value != TargetIndex && (uint)value < Sources.Length)
            {
                var choice = Sources[value];
                if (!Accepts(choice))
                {
                    Defer(source, value);
                    return;
                }
                var next = binding is null ? new RigParameterBinding(parameter.Id, source, Value) : binding with { Source = source };
                Update(Bind(next, choice));
            }
        }
    }

    private static RigParameterBinding Bind(RigParameterBinding value, DriverSource source) =>
        value with { SourceId = source.ControllerId!.Value, Output = source.Output };

    private void Defer(RigParameterSource source, int index)
    {
        // Keep the authored binding until there is an explicit, compatible destination.
        pending = source;
        pendingIndex = index;
        RefreshFields(expand: true);
    }

    public double Value
    {
        get => binding?.Value ?? parameter.DefaultValue;
        set
        {
            if (!refreshing && !orphan && pending is null && value != Value && parameter.Accepts(value))
            {
                Update(binding is null ? new(parameter.Id, RigParameterSource.Constant, value) : binding with { Value = value });
            }
        }
    }

    public int KeyIndex
    {
        get => HasKey ? keyIndex : -1;
        set
        {
            if (!refreshing && (uint)value < Keys.Length && value != keyIndex)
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
            if (!refreshing && HasKey && Selected is { } key && value != key.Time)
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
            if (!refreshing && HasKey && Selected is { } key && key.Value != value && parameter.Accepts(value))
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
            if (!refreshing && Selected is { } key && Interpolated && InterpolationIndex != value && Enum.IsDefined((InterpolationKind)value))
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
        if (current != value)
        {
            current = value;
            OnPropertyChanged(nameof(Title));
        }
        if (Curve && Expanded)
        {
            OnPropertyChanged(nameof(CanAdd));
        }
    }

    internal void Restore(RigParameterBinding? original, int index)
    {
        binding = original;
        keyIndex = Math.Max(0, index);
        RefreshFields();
    }

    internal void RefreshLanguage()
    {
        modes = null;
        interpolations = null;
        RefreshFields();
    }

    private void RefreshFields(bool expand = false)
    {
        // Replacing a ComboBox source can synchronously publish its previous selection.
        refreshing = true;
        try
        {
            if (expand)
            {
                Expanded = true;
            }
            OnPropertyChanged(string.Empty);
        }
        finally
        {
            refreshing = false;
        }
    }

    private void Update(RigParameterBinding? next)
    {
        pending = null;
        var changed = binding != next;
        binding = next;
        RefreshFields();
        if (changed)
        {
            change(next);
        }
    }
}
