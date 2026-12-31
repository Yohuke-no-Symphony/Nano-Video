using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private static double Increment(string property) => property switch
    {
        LayerChannels.LAYOUT_SIZE or "Position" or "MaskOffset" or "ChannelFontSize" or "LayerContentWidth" or "LayerContentHeight"
            or "ChannelMaskWidth" or "ChannelMaskHeight" or "ChannelRotation" or "ChannelRise" => 1,
        "Anchor" or "SequenceFocus" => .005,
        _ => .01
    };

    private void FollowPlayhead(Control field, Action refresh)
    {
        void ChangedPosition(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(transport.Position) && dragDocument is null && !field.IsKeyboardFocusWithin)
            {
                refresh();
            }
        }
        field.AttachedToVisualTree += (_, _) =>
        {
            transport.PropertyChanged += ChangedPosition;
            refresh();
        };
        field.DetachedFromVisualTree += (_, _) => transport.PropertyChanged -= ChangedPosition;
    }

    private void BindSequenceDrag(NumericDragLabel drag, Action<double> set)
    {
        drag.Started = BeginNumberDrag;
        drag.Preview = value => Apply(value, true);
        drag.Canceled = () => FinishNumberDrag(null);
        drag.Completed = value => FinishNumberDrag(() => Apply(value, false));
        void Apply(double value, bool preview)
        {
            try
            {
                if (preview)
                {
                    SequenceEditor.PreviewField(() => set(value));
                }
                else
                {
                    set(value);
                }
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or InvalidDataException)
            {
                if (!preview)
                {
                    LogTimelineWarning(ex.Message);
                }
            }
        }
    }

    private Grid SequenceVector(UiLabel title, Vector2 value, Action<Vector2> set, string property,
        Action<Vector2>? key = null, Panel? panel = null, Func<Vector2>? sample = null) =>
        SequenceChannels(title, value, v => set(v.Vector), property,
            key is null ? null : v => key(v.Vector), panel, sample is null ? null : () => sample());

    private static string AxisName(NumericLayout layout, int axis) =>
        "VectorAxis" + (layout == NumericLayout.Size ? NumericLayout.XY : layout).Axes[axis].ToUpperInvariant();

    private Grid SequenceChannels(UiLabel title, PropertyValue value, Action<PropertyValue> set, string property,
        Action<PropertyValue>? key = null, Panel? panel = null, Func<PropertyValue>? sample = null, NumericLayout? layout = null, bool asset = false)
    {
        layout ??= NumericLayout.For(value.Count);
        var axes = Enumerable.Range(0, layout.Count).Select(i => UiLanguage.Get(AxisName(layout, i))).ToArray();
        var originals = Enumerable.Range(0, value.Count).Select(i => value[i].ToString("R")).ToArray();
        var inputs = originals.Select(initial => new TextBox { Text = initial }).ToArray();
        var vector = new VectorEditor(inputs, Increment(property), axes);
        PropertyValue Current() => sample?.Invoke() ?? value;
        bool IsEdited()
        {
            for (var i = 0; i < inputs.Length; i++)
            {
                if (inputs[i].Text != originals[i])
                {
                    return true;
                }
            }
            return false;
        }
        if (sample is not null)
        {
            FollowPlayhead(vector, () =>
            {
                if (IsEdited())
                {
                    return;
                }
                var atTime = sample();
                for (var i = 0; i < inputs.Length; i++)
                {
                    inputs[i].Text = originals[i] = atTime[i].ToString("R");
                }
            });
        }
        for (var i = 0; i < inputs.Length; i++)
        {
            var axis = i;
            var label = vector.Labels[i];
            if (asset)
            {
                // A project edit must commit once. Timeline preview drags cannot own asset writes.
                label.Completed = number => set(Current().WithComponent(axis, number));
            }
            else
            {
                BindSequenceDrag(label, number => set(Current().WithComponent(axis, number)));
            }
            if (property == "SequenceFocus")
            {
                label.Minimum = 0;
                label.Maximum = 1;
            }
            else if (property == "MaskOffset")
            {
                label.Minimum = -32768;
                label.Maximum = 32768;
            }
            else if (layout == NumericLayout.Size)
            {
                label.Minimum = 1;
            }
        }

        void Submit(Action<PropertyValue> change) => _ = RunAsync(() =>
        {
            var next = Current();
            for (var i = 0; i < inputs.Length; i++)
            {
                if (inputs[i].Text != originals[i])
                {
                    var numeric = ReadNumericProperty(inputs[i].Text, axes[i], false);
                    next = next.WithComponent(i, layout == NumericLayout.Size ? Math.Max(1, numeric) : numeric);
                }
            }
            change(next);
            return Task.CompletedTask;
        });

        var apply = WorkbenchIcon.Button("Check", "Apply", () => Submit(set));
        apply.IsVisible = false;
        foreach (var input in inputs)
        {
            input.TextChanged += (_, _) => apply.IsVisible = dragDocument is null && IsEdited();
            input.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    Submit(set);
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    for (var i = 0; i < inputs.Length; i++)
                    {
                        inputs[i].Text = originals[i];
                    }
                    e.Handled = true;
                }
            };
        }
        var grid = WorkbenchTemplates.AnimatedField(vector, apply, key is null ? null : () => Submit(key));
        (panel ?? properties).Children.Add(new InspectorRow(title, grid, vector: true, vectorWidth: value.Count));
        return grid;
    }

    private void InspectVectorKey(TimelineRow row, Keyframe key, Action<Keyframe> update)
    {
        var layout = row.Layout(key.Channels);
        SequenceChannels(UiLanguage.Resource("SequenceValue"), key.NumericValue,
            value => update(key.WithValue(value)), row.Property!, layout: layout);
        var axis = SequenceEditor.CurveAxis < key.Channels ? SequenceEditor.CurveAxis : -1;
        var selector = new ComboBox
        {
            ItemsSource = Enumerable.Range(0, key.Channels).Select(i => Choice(AxisName(layout, i)))
                .Prepend(Choice("VectorAll")).ToArray(),
            SelectedIndex = axis + 1, HorizontalAlignment = HorizontalAlignment.Stretch
        };
        selector.SelectionChanged += (_, _) =>
        {
            if (selector.SelectedIndex >= 0 && selector.SelectedIndex != axis + 1)
            {
                SequenceEditor.CurveAxis = selector.SelectedIndex - 1;
                InspectSelection();
            }
        };
        properties.Children.Add(new InspectorRow(UiLanguage.Resource("VectorComponent"), selector));
        var component = key.Component(Math.Max(0, axis));
        var modes = Enum.GetValues<InterpolationKind>();
        var mixed = axis < 0 && Enumerable.Range(1, key.Channels - 1)
            .Any(i => key.Component(i).Interpolation != key.Interpolation);
        var interpolation = new ComboBox
        {
            ItemsSource = modes.Select(mode => Choice("Interpolation" + mode)).ToArray(),
            SelectedIndex = mixed ? -1 : Array.IndexOf(modes, component.Interpolation),
            PlaceholderText = UiLanguage.Get("VectorMixed"), HorizontalAlignment = HorizontalAlignment.Stretch
        };
        interpolation.SelectionChanged += (_, _) =>
        {
            if (interpolation.SelectedIndex >= 0)
            {
                var mode = modes[interpolation.SelectedIndex];
                var next = key;
                for (var i = 0; i < key.Channels; i++)
                {
                    if (axis < 0 || axis == i)
                    {
                        next = next.WithComponent(i, key.Component(i) with { Interpolation = mode });
                    }
                }
                update(next);
            }
        };
        properties.Children.Add(new InspectorRow(UiLanguage.Resource("SequenceInterpolation"), interpolation));
        if (mixed || component.Interpolation != InterpolationKind.Cubic)
        {
            return;
        }
        if (axis < 0)
        {
            void Tangent(bool incoming)
            {
                var values = key.NumericValue;
                for (var i = 0; i < key.Channels; i++)
                {
                    var part = key.Component(i);
                    values = values.WithComponent(i, incoming ? part.InTangent : part.OutTangent);
                }
                SequenceChannels(UiLanguage.Resource(incoming ? "SequenceInTangent" : "SequenceOutTangent"), values, v =>
                {
                    var next = key;
                    for (var i = 0; i < key.Channels; i++)
                    {
                        var part = key.Component(i);
                        next = next.WithComponent(i, incoming ? part with { InTangent = v[i] } : part with { OutTangent = v[i] });
                    }
                    update(next);
                }, "Tangent");
            }
            Tangent(true);
            Tangent(false);
        }
        else
        {
            SequenceNumber(UiLanguage.Resource("SequenceInTangent"), component.InTangent,
                v => update(key.WithComponent(axis, component with { InTangent = v })));
            SequenceNumber(UiLanguage.Resource("SequenceOutTangent"), component.OutTangent,
                v => update(key.WithComponent(axis, component with { OutTangent = v })));
        }
    }
}
