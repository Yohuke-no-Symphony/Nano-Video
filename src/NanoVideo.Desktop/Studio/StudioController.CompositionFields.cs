using System.Runtime.CompilerServices;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Timeline;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly ConditionalWeakTable<StackPanel, CompositionAddress> instanceFields = new();

    internal CompositionField[] CompositionFields(ProjectDocument document, CompositionAddress[]? filter = null, Guid? objectId = null)
    {
        var reflected = new Dictionary<Guid, (string, string, PropertyValue?)[]?>();
        IEnumerable<(string, string, PropertyValue?)>? Defaults(MaterialAsset asset)
        {
            if (!trust.IsTrusted)
            {
                return null;
            }
            if (!reflected.TryGetValue(asset.Id, out var fields))
            {
                try
                {
                    using var program = LoadMaterial(document, asset);
                    fields = program.Properties.Where(p => p.Widget is not ("hide" or "curve" or "gradient") &&
                            (p.IsTextureSlot && program.UsesTexture(p.Name) || p.IsNumeric && p.Defaults.Length is >= 1 and <= 4))
                        .Select(p => (p.Name, p.Title, p.IsTextureSlot ? (PropertyValue?)null : PropertyValue.From(p.Defaults)))
                        .ToArray();
                }
                catch (Exception error) when (error is IOException or InvalidDataException or InvalidOperationException or ArgumentException)
                {
                    fields = null;
                }
                reflected[asset.Id] = fields;
            }
            return fields;
        }
        static GraphAsset? Preset(Guid id) => GraphPresets.All.FirstOrDefault(graph => graph.Id == id) is { } graph
            ? GraphPresets.Localize(graph) : null;
        return CompositionProperties.Fields(document, Defaults, filter, objectId, Preset).ToArray();
    }

    private async Task ExposeCompositionAsync(Guid target, StackPanel host)
    {
        var sequence = Document.Sequence;
        var fields = CompositionFields(Document);
        var exposed = CompositionProperties.Published(sequence).ToDictionary(p => p.Address);
        if (fields.Length == 0 && exposed.Count == 0)
        {
            return;
        }
        var known = fields.Select(f => f.Address).ToHashSet();
        var missing = exposed.Values.Where(p => !known.Contains(p.Address)).ToArray();
        var current = fields.Where(f => f.Address.InstancePath.Length == 0 && f.Address.Target.ObjectId == target);
        var selected = instanceFields.TryGetValue(host, out var entry) && entry.InstancePath.FirstOrDefault() == target &&
            known.Contains(entry) ? entry : current.FirstOrDefault(f => f.Address.Target.Property is "Content" or "AssetId")?.Address ??
                current.FirstOrDefault()?.Address ?? fields.FirstOrDefault()?.Address;
        var name = new TextBox { Name = "CompositionFieldName" };
        var actions = Row();
        var content = Column();
        var dialog = Dialog(UiLanguage.Get("CompositionExpose"), content);
        var apply = Button(UiLanguage.Resource("Apply"), () => dialog.Close(1), true);
        apply.IsDefault = true;
        var remove = Button(UiLanguage.Resource("CompositionUnpublish"), () => dialog.Close(2));
        actions.Children.AddRange([apply, remove, Button(UiLanguage.Resource("Cancel"), () => dialog.Close(0))]);
        void Select(CompositionField field)
        {
            selected = field.Address;
            var parameter = exposed.GetValueOrDefault(selected);
            name.Text = parameter?.Name ?? CompositionFieldPicker.Label(field);
            remove.IsVisible = parameter is not null;
        }
        name.TextChanged += (_, _) => apply.IsEnabled = !string.IsNullOrWhiteSpace(name.Text);
        if (fields.Length > 0)
        {
            content.Children.Add(new CompositionFieldPicker(fields, selected, Select));
            content.Children.Add(new InspectorRow(UiLanguage.Resource("CompositionFieldName"), name));
        }
        else
        {
            apply.IsVisible = false;
            apply.IsDefault = false;
            remove.IsVisible = false;
        }
        if (missing.Length > 0)
        {
            var lost = new ComboBox
            {
                Name = "CompositionMissingParameters",
                ItemsSource = missing.Select(p => p.Name).ToArray(),
                SelectedIndex = 0,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            var unpublish = Button(UiLanguage.Resource("CompositionUnpublish"), () =>
            {
                if (lost.SelectedIndex >= 0)
                {
                    selected = missing[lost.SelectedIndex].Address;
                    dialog.Close(2);
                }
            });
            unpublish.Name = "CompositionUnpublishMissing";
            Grid.SetColumn(unpublish, 1);
            var group = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6, Children = { lost, unpublish } };
            content.Children.Add(new InspectorRow(UiLanguage.Resource("CompositionMissingParameters"), group));
        }
        content.Children.Add(actions);
        var action = await dialog.ShowDialog<int>(Window);
        if (action is 1 or 2 && selected is not null && sequence == Document.Sequence)
        {
            SequenceEditor.Commit(s => CompositionProperties.Expose(s, selected, action == 1 ? name.Text : null));
        }
    }

    private void ShowInstanceFields(Clip clip, PinnedInspector? pin, CompositionAddress? field)
    {
        var state = pin?.Fields ?? mainProperties;
        if (field is null)
        {
            instanceFields.Remove(state);
        }
        else
        {
            instanceFields.AddOrUpdate(state, field with { InstancePath = [clip.Id, .. field.InstancePath] });
        }
        if (pin is null)
        {
            InspectSelection();
        }
        else
        {
            RefreshPinned(pin);
        }
        RevealCard(state, clip.Id, "Content");
    }

    private void InspectInstanceFields(Clip clip, TimelineDocument child)
    {
        var host = properties;
        var pin = buildingInspector;
        // A card is rebuilt on edits. Keep the field path on the owning inspector instead.
        var state = pin?.Fields ?? mainProperties;
        var source = CompositionGraph.Resolve(Document, clip with { TextOverrides = [], ImageOverrides = [], PropertyOverrides = [] });
        var parameters = CompositionProperties.Published(child.Sequence).ToArray();
        var advanced = instanceFields.TryGetValue(state, out var selection) && selection.InstancePath.FirstOrDefault() == clip.Id;
        var local = CompositionProperties.LocalAddresses(clip).ToArray();
        var requested = parameters.Select(p => p.Address).Concat(local).Distinct().ToArray();
        var fields = CompositionFields(source, advanced ? null : requested);
        var indexed = fields.ToDictionary(f => f.Address);
        void Remember(CompositionAddress address) =>
            instanceFields.AddOrUpdate(state, address with { InstancePath = [clip.Id, .. address.InstancePath] });
        if (!advanced && parameters.Length > 0)
        {
            Section("Properties", UiLanguage.Resource("CompositionParameters"));
            foreach (var parameter in parameters)
            {
                if (indexed.TryGetValue(parameter.Address, out var field))
                {
                    InstanceValue(host, clip, field, parameter.Name, parameter.Id == parameter.Address.Target.ObjectId,
                        () => ShowInstanceFields(clip, pin, field.Address));
                }
            }
        }
        foreach (var address in requested.Where(a => !indexed.ContainsKey(a)))
        {
            var title = parameters.FirstOrDefault(p => p.Address == address)?.Name ?? address.Target.Property;
            var row = InspectorRow.Description(UiLanguage.Resource("CompositionMissingProperty"));
            var reset = WorkbenchIcon.Button("Trash", "CompositionRemoveOverride", () => ChangeInstance(clip, address, _ => new(address)));
            reset.Name = "CompositionRemoveOverride";
            reset.IsVisible = CompositionProperties.Local(clip, address) is not null;
            host.Children.Add(new InspectorRow(title, Row(row, reset)));
        }
        if (!advanced)
        {
            return;
        }
        if (fields.Length == 0)
        {
            host.Children.Add(InspectorRow.Description(UiLanguage.Resource("CompositionMissingProperty")));
            return;
        }
        var body = new StackPanel { Name = "CompositionFieldEditor", Spacing = 5 };
        var preferred = selection! with { InstancePath = selection!.InstancePath[1..] };
        if (preferred.Target.ObjectId == Guid.Empty)
        {
            preferred = local.FirstOrDefault(indexed.ContainsKey) ??
                parameters.FirstOrDefault(p => indexed.ContainsKey(p.Address))?.Address ?? fields[0].Address;
        }
        var picker = new CompositionFieldPicker(fields, preferred, field =>
        {
            Remember(field.Address);
            body.Children.Clear();
            var legacy = parameters.Any(p => p.Id == field.Address.Target.ObjectId && p.Address == field.Address);
            InstanceValue(body, clip, field, UiLanguage.Resource("SequenceValue"), legacy);
            if (field.Drivable || field.Animatable)
            {
                InstanceAnimation(body, clip, field, fields);
            }
        });
        host.Children.Add(picker);
        host.Children.Add(body);
    }

    private void ChangeInstance(Clip clip, CompositionAddress address, Func<CompositionOverride, CompositionOverride> change,
        bool legacy = false)
    {
        SequenceEditor.Commit(sequence => TimelineProperties.ChangeClip(sequence, clip.Id, current =>
        {
            var edited = CompositionProperties.Change(current, address, change, legacy);
            if (address.Target.Property == nameof(TextStyle.FaceIndex) && CompositionProperties.Local(edited, address)?.Value is { } face)
            {
                var context = CompositionProperties.Context(CompositionGraph.Resolve(Document, edited), address);
                if (context.Sequence.Tracks.SelectMany(track => track.Clips)
                    .FirstOrDefault(item => item.Id == address.Target.ObjectId)?.Text is { } text)
                {
                    RequireFontFace(context, TextStyles.Resolve(text, context.Resources).FontAssetId, face.Scalar);
                }
            }
            if (edited.PropertyOverrides.Any(p => p.Address == address && p.HasDrivers))
            {
                var context = CompositionProperties.Context(CompositionGraph.Resolve(Document, edited), address);
                PropertyFrame.Validate(context.Sequence);
            }
            return edited;
        }));
    }

    private void InstanceValue(Panel panel, Clip clip, CompositionField field, UiLabel title, bool legacy,
        Action? showAnimation = null)
    {
        var address = field.Address;
        var local = CompositionProperties.Local(clip, address);
        void Edit(Func<CompositionOverride, CompositionOverride> edit) => ChangeInstance(clip, address, edit, legacy);
        Grid grid;
        if (field.ProjectFont || field.AssetKind.HasValue)
        {
            (Guid? Id, string Name)[] options;
            Guid? current;
            if (field.ProjectFont)
            {
                options = [(null, UiLanguage.Get("StyleInheritFont")),
                    .. DefaultFonts.Choices(Document).Select(f => ((Guid?)f.Id, f.Name))];
                current = local?.FontAssetId ?? field.AssetId;
            }
            else
            {
                options = Document.Assets.Where(a => field.Accepts(a.Kind)).Select(a => ((Guid?)a.Id, a.Name)).ToArray();
                current = local?.AssetId ?? field.AssetId;
            }
            var types = field.ProjectFont ? ["Font"] : Enum.GetValues<AssetKind>().Where(field.Accepts)
                .Select(kind => kind.ToString()).ToArray();
            var target = new AssetReferenceField(clip.Id, address.Target.Property, types, current, true)
            {
                Address = address, InheritedFrom = clip.CompositionId, IsOverride = local?.HasValue == true,
                RequiresAudio = field.AssetKind == AssetKind.Audio
            };
            var picker = ReferencePicker(target, options, current,
                field.ProjectFont ? "CompositionProjectFont" : "CompositionAsset");
            grid = new() { ColumnDefinitions = new("*"), Children = { picker } };
            panel.Children.Add(new InspectorRow(title, grid));
        }
        else if (field.Text is { } text)
        {
            var content = local?.Text ?? text;
            var box = new TextBox { Text = content };
            grid = SequenceText(title, content, _ => Edit(p => p with { Text = box.Text ?? "" }), input: box, panel: panel);
        }
        else if ((local?.Value ?? field.Value) is { } value)
        {
            void Set(PropertyValue next) => Edit(p => p with { Value = next });
            if (field.Choices.Length != 0)
            {
                var choices = new ComboBox
                {
                    ItemsSource = field.Choices, SelectedIndex = (int)value.X, HorizontalAlignment = HorizontalAlignment.Stretch
                };
                choices.SelectionChanged += (_, _) =>
                {
                    if (choices.SelectedIndex >= 0 && choices.SelectedIndex != value.X)
                    {
                        Set(choices.SelectedIndex);
                    }
                };
                grid = new() { ColumnDefinitions = new("*"), Children = { choices } };
                panel.Children.Add(new InspectorRow(title, grid));
            }
            else if (field.Color)
            {
                var color = $"#{(uint)value.Scalar:X8}";
                grid = SequenceText(title, color, s => Set(Color.Parse(s).ToUInt32()), input: InspectorRow.ColorValue(color), panel: panel);
            }
            else if (field.Toggle)
            {
                var flag = new CheckBox { IsChecked = value.X != 0 };
                flag.Click += (_, _) => Set(flag.IsChecked == true ? 1 : 0);
                grid = new() { ColumnDefinitions = new("*"), Children = { flag } };
                panel.Children.Add(new InspectorRow(title, grid));
            }
            else
            {
                grid = InstanceNumber(panel, title, address.Target.Property, value, Set, field.Layout);
            }
        }
        else
        {
            return;
        }
        AutomationProperties.SetAutomationId(grid, "CompositionValue");
        if (showAnimation is not null && (field.Animatable || field.Drivable) &&
            ((local?.Keys ?? field.Keys).Length > 0 || local?.Offset is not null ||
             (local is null ? field.Drivers : CompositionProperties.Drivers(field.Drivers, local)).Any(d => d.Enabled)))
        {
            AddInstanceButton(grid, "Curve", "CompositionShowAnimation", showAnimation);
        }
        if (local?.HasValue == true)
        {
            AddRestore(grid, "CompositionResetValue", () => Edit(p => p.InheritValue()));
        }
    }

    private Grid InstanceNumber(Panel panel, UiLabel title, string channel, PropertyValue value, Action<PropertyValue> set,
        NumericLayout? layout = null)
    {
        if (value.Count == 1)
        {
            return SequenceNumber(title, value.X, v => set(v), panel: panel);
        }
        if (value.Count is 2 or 3)
        {
            return SequenceChannels(title, value, set, channel, panel: panel, layout: layout);
        }
        var fields = new DriverValueEditor(title.ToString(), value.Count, value);
        var apply = WorkbenchIcon.Button("Check", "Apply", () => _ = RunAsync(() =>
        {
            set(fields.Read());
            return Task.CompletedTask;
        }));
        Grid.SetColumn(apply, 1);
        var grid = new Grid { ColumnDefinitions = new("*,Auto"), Children = { fields, apply } };
        panel.Children.Add(new InspectorRow(title, grid, vector: true));
        return grid;
    }

    private static void AddRestore(Grid grid, string key, Action action) => AddInstanceButton(grid, "Undo", key, action);

    private static void AddInstanceButton(Grid grid, string icon, string key, Action action)
    {
        var button = WorkbenchIcon.Button(icon, key, action);
        button.Name = key;
        Grid.SetColumn(button, grid.ColumnDefinitions.Count);
        grid.ColumnDefinitions.Add(new(GridLength.Auto));
        grid.Children.Add(button);
    }
}
