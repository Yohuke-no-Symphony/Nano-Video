using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    internal static Window DriverDialog(UiLabel title, PropertyDriver? previous, DriverSource[] sources,
        int count, Action<PropertyDriver> commit, Func<Window, Guid?, Task<DriverSource[]>>? manageMusic = null,
        FrameRate? rate = null)
    {
        var original = previous ?? new PropertyDriver(Guid.NewGuid(), DriverOperation.Add);
        var model = new DriverEditorViewModel(original);
        var view = new DriverEditorView(model, original, count, rate);
        var mode = previous is null ? "DriverAddStep" : "DriverEdit";
        var window = Dialog(UiLanguage.Format("DriverNotice", title, UiLanguage.Get(mode)), view);
        var choices = new List<DriverSource> { new(UiLanguage.Get("DriverConstant"), 1) };
        choices.AddRange(sources);
        var first = choices.FindIndex(s => s.Matches(original));
        if (first < 0)
        {
            first = choices.Count;
            choices.Add(new(UiLanguage.Get("MusicMissing"), count, original.Source, original.ControllerId, original.Output));
        }
        var source = view.DriverSource;
        source.ItemsSource = choices.ToArray();
        source.SelectedIndex = first;
        var channel = view.DriverChannel;
        var mapping = original.Mapping ?? new();
        var selectedCurve = DriverResponse.Find(mapping.Curve);
        var presets = DriverResponse.Presets;
        view.DriverResponse.ItemsSource = (selectedCurve == presets.Length ? presets.Append("DriverCustom") : presets)
            .Select(key => UiLanguage.Get(key)).ToArray();
        view.DriverResponse.SelectedIndex = selectedCurve;
        var error = view.Error;
        DriverSource Current() => (DriverSource)source.SelectedItem!;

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
            model.Source = selected;
        }
        source.SelectionChanged += (_, _) => ChooseSource();
        ChooseSource();

        void Apply()
        {
            try
            {
                var op = model.Operation;
                var selected = op == DriverOperation.Clamp ? choices[0] : Current();
                var limit = op == DriverOperation.Clamp;
                var min = limit ? view.DriverLow.Read() : original.Minimum;
                var max = limit ? view.DriverHigh.Read() : original.Maximum;
                var ratio = op == DriverOperation.Blend ? view.DriverWeight.Read().X : original.Weight;
                var mapped = model.HasMapping;
                var bounds = mapped ? view.DriverInput.Read() : default;
                var attackSeconds = model.HasEnvelope ? view.DriverAttack.Read().Scalar : 0;
                var releaseSeconds = model.HasEnvelope ? view.DriverRelease.Read().Scalar : 0;
                if (attackSeconds < 0 || releaseSeconds < 0 ||
                    limit && Enumerable.Range(0, count).Any(i => min[i] > max[i]) ||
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
                    Value = selected.Constant && !limit ? view.DriverAmount.Read() : original.Value,
                    Mapping = !mapped ? null : mapping with
                    {
                        InputMin = bounds.X, InputMax = bounds.Y, OutputMin = view.OutputLow.Read(), OutputMax = view.OutputHigh.Read(),
                        Attack = attackSeconds, Release = releaseSeconds,
                        Curve = DriverResponse.Curve(view.DriverResponse.SelectedIndex, mapping.Curve)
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
        view.Cancel.Command = new RelayCommand(window.Close);
        view.DriverApply.Command = new RelayCommand(Apply);
        if (manageMusic is not null)
        {
            view.ManageMusic.IsVisible = true;
            view.ManageMusic.Command = new RelayCommand(() => _ = OpenSources());
            async Task OpenSources()
            {
                var choice = Current();
                try
                {
                    var fresh = await manageMusic(window, choice.IsMusic ? choice.ControllerId : null);
                    var newSource = fresh.FirstOrDefault(s => s.IsMusic && !choices.Any(old => old.ControllerId == s.ControllerId));
                    choices.RemoveRange(1, choices.Count - 1);
                    choices.AddRange(fresh);
                    var index = choices.FindIndex(s => s.Address == choice.Address && s.ControllerId == choice.ControllerId &&
                        s.Output == choice.Output);
                    source.ItemsSource = choices.ToArray();
                    source.SelectedIndex = newSource is not null ? choices.IndexOf(newSource) : Math.Max(0, index);
                }
                catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or InvalidDataException)
                {
                    error.Text = ex.Message;
                    error.IsVisible = true;
                }
            }
        }
        return window;
    }
}
