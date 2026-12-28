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
        "Position" or "MaskOffset" or "ChannelFontSize" or "LayerContentWidth" or "LayerContentHeight"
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
        drag.Preview = value =>
        {
            try
            {
                SequenceEditor.PreviewField(() => set(value));
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or InvalidDataException)
            {
                transport.Status = ex.Message;
            }
        };
        drag.Canceled = () => FinishNumberDrag(null);
        drag.Completed = value => FinishNumberDrag(() => set(value));
    }

    private Grid SequenceVector(UiLabel title, Vector2 value, Action<Vector2> set, string property,
        Action<Vector2>? key = null, Panel? panel = null, Func<Vector2>? sample = null)
    {
        var originalX = value.X.ToString("R");
        var originalY = value.Y.ToString("R");
        var x = new TextBox { Text = originalX };
        var y = new TextBox { Text = originalY };
        var vector = new VectorEditor(x, y, Increment(property));
        Vector2 Current() => sample?.Invoke() ?? value;
        if (sample is not null)
        {
            FollowPlayhead(vector, () =>
            {
                if (x.Text == originalX && y.Text == originalY)
                {
                    var atTime = sample();
                    x.Text = originalX = atTime.X.ToString("R");
                    y.Text = originalY = atTime.Y.ToString("R");
                }
            });
        }
        BindSequenceDrag(vector.XLabel, number => set(Current() with { X = number }));
        BindSequenceDrag(vector.YLabel, number => set(Current() with { Y = number }));
        if (property == "SequenceFocus")
        {
            vector.XLabel.Minimum = vector.YLabel.Minimum = 0;
            vector.XLabel.Maximum = vector.YLabel.Maximum = 1;
        }
        if (property == "MaskOffset")
        {
            vector.XLabel.Minimum = vector.YLabel.Minimum = -32768;
            vector.XLabel.Maximum = vector.YLabel.Maximum = 32768;
        }

        void Submit(Action<Vector2> change) => _ = RunAsync(() =>
        {
            var initial = Current();
            change(new(x.Text == originalX ? initial.X : ReadNumericProperty(x.Text, "X", false),
                y.Text == originalY ? initial.Y : ReadNumericProperty(y.Text, "Y", false)));
            return Task.CompletedTask;
        });

        var apply = WorkbenchIcon.Button("Check", "Apply", () => Submit(set));
        apply.IsVisible = false;
        foreach (var input in new[] { x, y })
        {
            input.TextChanged += (_, _) => apply.IsVisible = dragDocument is null && (x.Text != originalX || y.Text != originalY);
            input.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    Submit(set);
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    x.Text = originalX;
                    y.Text = originalY;
                    e.Handled = true;
                }
            };
        }
        var grid = new Grid { ColumnDefinitions = new("*,Auto,Auto"), Children = { vector, apply } };
        Grid.SetColumn(apply, 1);
        if (key is not null)
        {
            var add = WorkbenchIcon.Button("Keyframe", "SequenceAddKey", () => Submit(key));
            Grid.SetColumn(add, 2);
            grid.Children.Add(add);
        }
        (panel ?? properties).Children.Add(new InspectorRow(title, grid, vector: true));
        return grid;
    }

    private void InspectVectorKey(TimelineRow row, Keyframe key, Action<Keyframe> update)
    {
        SequenceVector(UiLanguage.Resource("SequenceValue"), key.Vector,
            value => update(key with { Vector = value }), row.Property!);
        var axis = SequenceEditor.CurveAxis;
        var selector = new ComboBox
        {
            ItemsSource = new[] { Choice("VectorAll"), Choice("VectorAxisX"), Choice("VectorAxisY") },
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
        var mixed = axis < 0 && key.Interpolation != key.InterpolationY;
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
                update(axis < 0 ? key with { Interpolation = mode, InterpolationY = mode }
                    : key.WithComponent(axis, component with { Interpolation = mode }));
            }
        };
        properties.Children.Add(new InspectorRow(UiLanguage.Resource("SequenceInterpolation"), interpolation));
        if (mixed || component.Interpolation != InterpolationKind.Cubic)
        {
            return;
        }
        if (axis < 0)
        {
            SequenceVector(UiLanguage.Resource("SequenceInTangent"), new(key.InTangent, key.InTangentY),
                v => update(key with { InTangent = v.X, InTangentY = v.Y }), "Tangent");
            SequenceVector(UiLanguage.Resource("SequenceOutTangent"), new(key.OutTangent, key.OutTangentY),
                v => update(key with { OutTangent = v.X, OutTangentY = v.Y }), "Tangent");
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
