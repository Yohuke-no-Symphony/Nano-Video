using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    internal static Window DriverDialog(UiLabel title, PropertyDriver? previous, DriverSource[] sources,
        int count, Action<PropertyDriver> commit)
    {
        var original = previous ?? new PropertyDriver(Guid.NewGuid(), DriverOperation.Add);
        var body = Column();
        var mode = previous is null ? "DriverAddStep" : "DriverEdit";
        var window = Dialog(UiLanguage.Format("DriverNotice", title, UiLanguage.Get(mode)), body);
        InspectorRow Field(string key, Control input)
        {
            var row = new InspectorRow(UiLanguage.Resource(key), input);
            input.Name = key;
            input.HorizontalAlignment = HorizontalAlignment.Stretch;
            body.Children.Add(row);
            return row;
        }
        var operations = Enum.GetValues<DriverOperation>();
        var operation = new ComboBox
        {
            ItemsSource = operations.Select(op => UiLanguage.Get("Driver" + op)).ToArray(),
            SelectedIndex = Array.IndexOf(operations, original.Operation)
        };
        Field("DriverOperation", operation);
        var choices = new List<DriverSource> { new(UiLanguage.Get("DriverConstant"), 1) };
        choices.AddRange(sources);
        var first = choices.FindIndex(s => s.Matches(original));
        if (first < 0)
        {
            first = choices.Count;
            choices.Add(new(UiLanguage.Get("SequenceMissing"), count, original.Source, original.ControllerId, original.Output));
        }
        var source = new ComboBox { ItemsSource = choices, SelectedIndex = first };
        var from = Field("DriverSource", source);
        var channel = new ComboBox();
        var part = Field("DriverChannel", channel);
        var value = new DriverValueEditor("DriverAmount", count, original.Value);
        var amount = Field("DriverAmount", value);
        var weight = new DriverValueEditor("DriverWeight", 1, original.Weight);
        var blend = Field("DriverWeight", weight);
        var minimum = new DriverValueEditor("DriverLow", count, original.Minimum);
        var maximum = new DriverValueEditor("DriverHigh", count, original.Maximum);
        var low = Field("DriverLow", minimum);
        var high = Field("DriverHigh", maximum);
        var mapping = original.Mapping ?? new();
        var convert = new CheckBox { Content = UiLanguage.Get("DriverMap"), IsChecked = original.Mapping is not null };
        body.Children.Add(convert);
        var input = new DriverValueEditor("DriverInput", 2, new(mapping.InputMin, mapping.InputMax));
        var range = Field("DriverInput", input);
        var outputLow = new DriverValueEditor("DriverLow", count, mapping.OutputMin);
        var outputHigh = new DriverValueEditor("DriverHigh", count, mapping.OutputMax);
        var output = Field("DriverOutput", Column(outputLow, outputHigh));
        var selectedCurve = DriverResponse.Find(mapping.Curve);
        var presets = DriverResponse.Presets;
        var response = new ComboBox
        {
            ItemsSource = (selectedCurve == presets.Length ? presets.Append("DriverCustom") : presets)
                .Select(key => UiLanguage.Get(key)).ToArray(),
            SelectedIndex = selectedCurve
        };
        var curve = Field("DriverResponse", response);
        var error = Label("", 12);
        error.IsVisible = false;
        error.Foreground = Brush.Parse("#E5AC74");

        DriverSource Current() => (DriverSource)source.SelectedItem!;
        void Refresh()
        {
            if (operation.SelectedIndex < 0 || source.SelectedIndex < 0)
            {
                return;
            }
            var op = operations[operation.SelectedIndex];
            var limit = op == DriverOperation.Clamp;
            var choice = Current();
            low.IsVisible = high.IsVisible = limit;
            blend.IsVisible = op == DriverOperation.Blend;
            from.IsVisible = !limit;
            amount.IsVisible = !limit && choice.Constant;
            part.IsVisible = !limit && choice.Channels > 1;
            convert.IsVisible = !limit;
            range.IsVisible = output.IsVisible = curve.IsVisible = !limit && convert.IsChecked == true;
            error.IsVisible = false;
        }
        void ChooseSource()
        {
            if (source.SelectedIndex < 0)
            {
                return;
            }
            var selected = Current();
            var channels = selected.Channels;
            var all = channels == count;
            var names = (channels == 2 ? "XY" : "RGBA").Take(channels).Select(c => c.ToString()).ToList();
            if (all)
            {
                names.Insert(0, UiLanguage.Get("DriverFull"));
            }
            channel.ItemsSource = names;
            channel.SelectedIndex = selected.Matches(original) && original.Channel is { } index && index < channels
                ? index + (all ? 1 : 0) : 0;
            Refresh();
        }
        operation.SelectionChanged += (_, _) => Refresh();
        source.SelectionChanged += (_, _) => ChooseSource();
        convert.IsCheckedChanged += (_, _) => Refresh();
        ChooseSource();

        void Apply()
        {
            try
            {
                var op = operations[operation.SelectedIndex];
                var selected = op == DriverOperation.Clamp ? choices[0] : Current();
                var limit = op == DriverOperation.Clamp;
                var min = limit ? minimum.Read() : original.Minimum;
                var max = limit ? maximum.Read() : original.Maximum;
                var ratio = op == DriverOperation.Blend ? weight.Read().X : original.Weight;
                var mapped = convert.IsVisible && convert.IsChecked == true;
                var bounds = mapped ? input.Read() : default;
                if (limit && Enumerable.Range(0, count).Any(i => min[i] > max[i]) ||
                    op == DriverOperation.Blend && ratio is < 0 or > 1 || mapped && bounds.X == bounds.Y)
                {
                    throw new InvalidDataException(UiLanguage.Get("DriverInvalidRange"));
                }
                var axis = channel.SelectedIndex - (count == selected.Channels ? 1 : 0);
                commit(original with
                {
                    Operation = op, Minimum = min, Maximum = max, Weight = ratio,
                    Source = selected.Address, ControllerId = selected.ControllerId, Output = selected.Output,
                    Channel = selected.Channels > 1 && axis >= 0 ? axis : null,
                    Value = selected.Constant && !limit ? value.Read() : original.Value,
                    Mapping = !mapped ? null : mapping with
                    {
                        InputMin = bounds.X, InputMax = bounds.Y, OutputMin = outputLow.Read(), OutputMax = outputHigh.Read(),
                        Curve = DriverResponse.Curve(response.SelectedIndex, mapping.Curve)
                    }
                });
                window.Close();
            }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentException or InvalidOperationException)
            {
                error.Text = ex.Message;
                error.IsVisible = true;
            }
        }
        var cancel = Button(UiLanguage.Resource("Cancel"), window.Close);
        cancel.IsCancel = true;
        var save = Button(UiLanguage.Resource("Apply"), Apply, true);
        save.Name = "DriverApply";
        save.IsDefault = true;
        var actions = Row(cancel, save);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        body.Children.Add(error);
        body.Children.Add(actions);
        return window;
    }
}
