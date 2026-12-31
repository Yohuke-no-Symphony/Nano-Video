using Avalonia.Controls;
using Avalonia.Layout;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private void InspectSuspendedGenerators(Clip clip, bool locked, Action<GeneratorContent> replace)
    {
        if (clip.SuspendedGenerators is not { Length: > 0 } saved)
        {
            return;
        }
        var document = Document;
        var graphs = document.Graphs.Where(graph => graph.Kind == GraphKind.Generator).ToDictionary(graph => graph.Id);
        var choice = new ComboBox
        {
            Name = "SuspendedGenerators", HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = saved.Select(item =>
                $"{graphs.GetValueOrDefault(item.GraphId)?.Name ?? UiLanguage.Get("SequenceMissing")} · {item.Id.ToString("N")[..8]}").ToArray(),
            SelectedIndex = 0
        };
        var restore = Button(UiLanguage.Resource("CompositionRestoreOverride"), () =>
        {
            if (choice.SelectedIndex >= 0 && graphs.ContainsKey(saved[choice.SelectedIndex].GraphId))
            {
                replace(new GeneratorContent { Generator = saved[choice.SelectedIndex] });
            }
        });
        restore.Name = "RestoreGenerator";
        var discard = WorkbenchIcon.Button("Trash", "CompositionRemoveOverride", () =>
        {
            if (!locked && ReferenceEquals(document, Document) && choice.SelectedIndex >= 0)
            {
                var id = saved[choice.SelectedIndex].Id;
                SequenceEditor.Commit(sequence => ClipComponents.DiscardGenerator(sequence, clip.Id, id));
            }
        });
        discard.Name = "DiscardGenerator";
        void Update() => restore.IsEnabled = !locked && choice.SelectedIndex >= 0 &&
            graphs.ContainsKey(saved[choice.SelectedIndex].GraphId);
        choice.SelectionChanged += (_, _) => Update();
        Update();
        var panel = Column(new InspectorRow(UiLanguage.Resource("ComponentSavedGenerator"), choice, vector: true),
            Row(restore, discard));
        panel.IsEnabled = !locked;
        properties.Children.Add(panel);
    }

    private void InspectSuspendedOverrides(Clip clip, bool locked)
    {
        if (clip.SuspendedOverrides is not { Length: > 0 } saved)
        {
            return;
        }
        var document = Document;
        var timelines = document.Timelines.ToDictionary(t => t.Id);
        var fields = SuspendedTargets(document, clip);

        string Description(SuspendedCompositionOverride item)
        {
            var source = timelines.GetValueOrDefault(item.CompositionId);
            var edit = item.Edit;
            var field = source is null ? null : CompositionProperties.Published(source.Sequence)
                .FirstOrDefault(parameter => parameter.Address == edit.Address);
            var name = source?.Name ?? item.CompositionId.ToString("N")[..8];
            var label = item.IsInput
                ? source?.Sequence.Blackboard.Variables.FirstOrDefault(v => v.Id == edit.Address.Target.ObjectId)?.Name
                : field?.Name;
            label ??= edit.Address.Target.Property;
            var value = edit.Text ?? document.Assets.FirstOrDefault(asset => asset.Id == edit.AssetId)?.Name ??
                edit.Value?.ToString() ?? edit.Offset?.ToString() ?? edit.Id.ToString("N")[..8];
            return $"{name} / {label} · {value}";
        }

        var stored = new ComboBox
        {
            Name = "SuspendedCompositionOverrides", HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = saved.Select(Description).ToArray(), SelectedIndex = 0
        };
        var target = new ComboBox
        {
            Name = "CompositionOverrideTarget", HorizontalAlignment = HorizontalAlignment.Stretch,
            PlaceholderText = UiLanguage.Get("CompositionOverrideTarget")
        };
        CompositionField[] choices = [];
        void Apply(bool original)
        {
            if (locked || !ReferenceEquals(document, Document) || stored.SelectedIndex < 0 ||
                !original && target.SelectedIndex < 0)
            {
                return;
            }
            var edit = saved[stored.SelectedIndex].Edit;
            var address = original ? edit.Address : choices[target.SelectedIndex].Address;
            SequenceEditor.Commit(sequence =>
            {
                var next = ClipComponents.RestoreOverride(sequence, clip.Id, edit.Id, original ? null : address);
                var instance = ClipComponents.GetClip(next, clip.Id);
                var context = CompositionProperties.Context(CompositionGraph.Resolve(document, instance), address);
                PropertyFrame.Validate(context.Sequence);
                return next;
            });
        }

        var restore = Button(UiLanguage.Resource("CompositionRestoreOverride"), () => Apply(true));
        restore.Name = "RestoreCompositionOverride";
        var bind = Button(UiLanguage.Resource("VariantRebind"), () => Apply(false));
        bind.Name = "RebindCompositionOverride";
        var remove = WorkbenchIcon.Button("Trash", "CompositionRemoveOverride", () =>
        {
            if (!locked && ReferenceEquals(document, Document) && stored.SelectedIndex >= 0)
            {
                var edit = saved[stored.SelectedIndex].Edit;
                SequenceEditor.Commit(sequence => ClipComponents.DiscardOverride(sequence, clip.Id, edit.Id));
            }
        });
        remove.Name = "DiscardCompositionOverride";
        var row = new InspectorRow(UiLanguage.Resource("CompositionOverrideTarget"), target, vector: true);
        void Update()
        {
            if (stored.SelectedIndex < 0)
            {
                return;
            }
            var item = saved[stored.SelectedIndex];
            var matching = item.IsInput ? [] : fields.Where(field => AcceptsOverride(document, field, item.Edit)).ToArray();
            restore.IsEnabled = !locked && item.CompositionId == clip.CompositionId &&
                matching.Any(field => field.Address == item.Edit.Address);
            choices = matching.Where(field => !restore.IsEnabled || field.Address != item.Edit.Address).ToArray();
            target.ItemsSource = choices.Select((field, index) =>
                $"{index + 1} · {field.Owner} / {CompositionFieldPicker.Label(field)}").ToArray();
            target.SelectedIndex = -1;
            bind.IsEnabled = false;
            row.IsVisible = bind.IsVisible = choices.Length > 0;
        }
        stored.SelectionChanged += (_, _) => Update();
        target.SelectionChanged += (_, _) => bind.IsEnabled = !locked && target.SelectedIndex >= 0;
        Update();
        var buttons = new WrapPanel { Children = { restore, bind, remove } };
        var panel = Column(new InspectorRow(UiLanguage.Resource("CompositionSuspendedOverrides"), stored, vector: true),
            row, buttons);
        panel.IsEnabled = !locked;
        properties.Children.Add(panel);
    }

    internal CompositionField[] SuspendedTargets(ProjectDocument document, Clip clip)
    {
        if (clip.CompositionId is not { } id || !document.Timelines.Any(timeline => timeline.Id == id))
        {
            return [];
        }
        var occupied = CompositionProperties.LocalAddresses(clip).ToHashSet();
        var source = CompositionGraph.Resolve(document, clip with
        {
            TextOverrides = [], ImageOverrides = [], PropertyOverrides = []
        });
        return CompositionFields(source).Where(field => !occupied.Contains(field.Address)).ToArray();
    }

    internal static bool AcceptsOverride(ProjectDocument document, CompositionField field, CompositionOverride edit)
    {
        if (edit.Text is not null)
        {
            return field.Text is not null && edit.Address.Target.Property == field.Address.Target.Property;
        }
        if (edit.AssetId is { } asset)
        {
            return document.Assets.Any(item => item.Id == asset && field.Accepts(item.Kind));
        }
        if (edit.FontAssetId is { } font)
        {
            return field.ProjectFont && DefaultFonts.Choices(document).Any(item => item.Id == font);
        }
        return field.Value is { } value && (edit.Value is null || edit.Value.Value.Count == value.Count) &&
            (edit.Offset is null || field.Drivable && edit.Offset.Value.Count == value.Count) &&
            (edit.Keys is null || field.Animatable && edit.Keys.All(key => key.Channels == value.Count)) &&
            (!edit.HasDrivers || field.Drivable &&
                edit.EditedDrivers.Select(driver => driver.Id).Concat(edit.RemovedDrivers)
                    .All(id => field.Drivers.Any(driver => driver.Id == id)));
    }
}
