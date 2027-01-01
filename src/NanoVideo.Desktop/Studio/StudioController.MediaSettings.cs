using System.Globalization;
using Avalonia.Controls;
using Avalonia.Layout;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private Control MediaImportInspector(IEnumerable<ProjectAsset> selection)
    {
        var project = ProjectId;
        var sources = selection.ToArray();
        var model = new MediaSettingsDraft(sources);
        var body = WorkbenchTemplates.FieldGroup(compact: true);
        var revert = new Button { FontSize = 12 };
        var apply = new Button { FontSize = 12, Classes = { "primary" } };
        Title("Revert").Bind(revert, ContentControl.ContentProperty);
        Title("Apply").Bind(apply, ContentControl.ContentProperty);
        var reimport = Button(Title("Reimport"), () =>
        {
            if (project == ProjectId && !Operations.IsEditingRestricted)
            {
                ReimportAssets(model.Ids.ToArray());
            }
        });
        revert.Name = "MediaRevert";
        apply.Name = "MediaApply";
        reimport.Name = "MediaReimport";
        var error = InspectorRow.Description(UiLanguage.Resource("MediaImportSettingsInvalid"));
        var actions = WorkbenchTemplates.Presets();
        actions.Children.AddRange([reimport, revert, apply]);
        revert.Click += (_, _) => Reset();
        apply.Click += (_, _) => Apply();
        Reset();
        return new InspectorSection(Title("Title"), body, expanded: true) { Name = "MediaImportSettings" };

        static UiLabel Title(string field) => UiLanguage.Resource("MediaSettings" + field);

        void Reset()
        {
            body.Children.Clear();
            model = new(sources);
            AddImportFields(body, sources[0].Kind, model, Refresh);
            body.Children.Add(error);
            body.Children.Add(actions);
            Refresh();
        }

        void Refresh()
        {
            revert.IsEnabled = model.Modified;
            apply.IsEnabled = model.Valid && model.Modified;
            reimport.IsEnabled = !model.Modified;
            error.IsVisible = !model.Valid;
        }

        void Apply()
        {
            if (project != ProjectId || Operations.IsEditingRestricted || !model.Valid || !model.Modified)
            {
                return;
            }
            var next = model.Apply(Document);
            if (next == Document)
            {
                return;
            }
            sources = next.Assets.Where(a => model.Ids.Contains(a.Id)).ToArray();
            Edit(next, "MediaSettingsTitle");
            if (sources.Length != 0)
            {
                Reset();
            }
        }

    }

    internal static void AddImportFields(Panel body, AssetKind kind, MediaSettingsDraft model, Action refresh)
    {
        static UiLabel Title(string field) => UiLanguage.Resource("MediaSettings" + field);

        switch (kind)
        {
            case AssetKind.Image:
                Number("MaxImageSize", s => s.MaxImageSize, (s, n) => s with { MaxImageSize = (int)n }, 0, int.MaxValue);
                Options("Filter", s => s.Filter, (s, value) => s with { Filter = value });
                Toggle("Mipmaps", s => s.Mipmaps, (s, value) => s with { Mipmaps = value });
                Options("Alpha", s => s.Alpha, (s, value) => s with { Alpha = value });
                Toggle("BleedTransparentEdges", s => s.BleedTransparentEdges, (s, value) => s with { BleedTransparentEdges = value });
                Options("Precision", s => s.Precision, (s, value) => s with { Precision = value });
                break;
            case AssetKind.Video:
                Toggle("VideoProxy", s => s.VideoProxy, (s, value) => s with { VideoProxy = value });
                Number("ProxySize", s => s.ProxySize, (s, n) => s with { ProxySize = (int)n }, 1, int.MaxValue);
                Number("ProxyQuality", s => s.ProxyQuality, (s, n) => s with { ProxyQuality = (int)n }, 1, 100);
                Toggle("VideoAudio", s => s.VideoAudio, (s, value) => s with { VideoAudio = value });
                Toggle("Preload", s => s.Preload, (s, value) => s with { Preload = value });
                break;
            case AssetKind.Audio:
                Options("Channels", s => s.Channels, (s, value) => s with { Channels = value });
                Options("Resampling", s => s.Resampling, (s, value) => s with { Resampling = value });
                Number("GainDb", s => s.GainDb, (s, n) => s with { GainDb = n }, double.MinValue, 20 * Math.Log10(float.MaxValue), .1);
                Toggle("NormalizePeak", s => s.NormalizePeak, (s, value) => s with { NormalizePeak = value });
                Toggle("Preload", s => s.Preload, (s, value) => s with { Preload = value });
                break;
            case AssetKind.Midi:
                Number("MidiTrack", s => s.MidiTrack + 1d, (s, n) => s with { MidiTrack = (int)n - 1 }, 0, int.MaxValue);
                Number("MidiChannel", s => s.MidiChannel, (s, n) => s with { MidiChannel = (int)n }, 0, 16);
                Number("Transpose", s => s.Transpose, (s, n) => s with { Transpose = (int)n }, -127, 127);
                Number("VelocityScale", s => s.VelocityScale, (s, n) => s with { VelocityScale = n }, 0, double.MaxValue, .01);
                break;
        }

        void Number(string field, Func<MediaImportSettings, double> get,
            Func<MediaImportSettings, double, MediaImportSettings> set, double minimum, double maximum, double step = 1)
        {
            var current = model.Common(get);
            var input = new TextBox
            {
                Name = "Media" + field,
                Text = current?.ToString("R", CultureInfo.CurrentCulture) ?? "",
                PlaceholderText = current is null ? UiLanguage.Get("VectorMixed") : null
            };
            var drag = new NumericDragLabel(input, step)
            {
                Minimum = minimum, Maximum = maximum, SnapToStep = step == 1, Fallback = () => get(new())
            };
            body.Children.Add(new InspectorRow(Title(field), input, drag: drag));
            input.TextChanging += (_, _) =>
            {
                var valid = (double.TryParse(input.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) ||
                    double.TryParse(input.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) &&
                    double.IsFinite(value) && value >= minimum && value <= maximum && (step != 1 || value == Math.Truncate(value));
                var clear = current is null && string.IsNullOrWhiteSpace(input.Text);
                model.Set(field, clear ? null : s => set(s, value), clear || valid);
                refresh();
            };
        }

        void Toggle(string field, Func<MediaImportSettings, bool> get,
            Func<MediaImportSettings, bool, MediaImportSettings> set)
        {
            var check = new CheckBox { Name = "Media" + field, IsChecked = model.Common(get) };
            body.Children.Add(new InspectorRow(Title(field), check));
            check.IsCheckedChanged += (_, _) =>
            {
                model.Set(field, check.IsChecked is { } value ? s => set(s, value) : null);
                refresh();
            };
        }

        void Options<T>(string field, Func<MediaImportSettings, T> get,
            Func<MediaImportSettings, T, MediaImportSettings> set) where T : struct, Enum
        {
            var current = model.Common(get);
            var values = Enum.GetValues<T>();
            var picker = new ComboBox
            {
                Name = "Media" + field, HorizontalAlignment = HorizontalAlignment.Stretch,
                PlaceholderText = UiLanguage.Get("VectorMixed")
            };
            foreach (var item in values)
            {
                var choice = new ComboBoxItem();
                Title(item.ToString()).Bind(choice, ContentControl.ContentProperty);
                picker.Items.Add(choice);
            }
            picker.SelectedIndex = current.HasValue ? Array.IndexOf(values, current.Value) : -1;
            body.Children.Add(new InspectorRow(Title(field), picker, minimumEditorWidth: 95));
            picker.SelectionChanged += (_, _) =>
            {
                var index = picker.SelectedIndex;
                model.Set(field, index < 0 ? null : s => set(s, values[index]));
                refresh();
            };
        }
    }
}
