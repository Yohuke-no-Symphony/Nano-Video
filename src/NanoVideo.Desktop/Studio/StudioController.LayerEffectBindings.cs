using Avalonia.Controls;
using Avalonia.Layout;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;
using NanoVideo.Scripting;
using NanoVideo.Timeline;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private async Task<EffectInstance?> BindLayerEffectAsync(GraphAsset asset, Guid clipId)
    {
        var project = ProjectId;
        var revision = Revision;
        var document = Document;
        var instance = LayerEffectApplication.Create(document, asset);
        var ports = asset.Definition!.Ports.Where(port => port.Kind != LayerEffectPortKind.Value).ToArray();
        var fields = Column();
        var actions = Row();
        var scroll = new ScrollViewer { Content = fields, MaxHeight = 410 };
        var dialog = Dialog(asset.Name, Column(scroll, actions));
        var accept = Button(UiLanguage.Resource("Ok"), () => dialog.Close(true), true);
        bool Ready() => ports.All(port => instance.Bindings.ContainsKey(port.Id.ToString("N")));
        foreach (var port in ports)
        {
            var key = port.Id.ToString("N");
            var choices = LayerEffectChoices(asset, port, clipId).ToArray();
            if (choices.Length == 0)
            {
                throw new InvalidOperationException(UiLanguage.Format("LayerEffectMissingInput", asset.Name, port.Label));
            }
            if (instance.Bindings.TryGetValue(key, out var current) && choices.Any(choice => choice.Id == current))
            {
                continue;
            }
            instance = instance.Bind(key, null);
            var field = new ComboBox
            {
                ItemsSource = choices.Select(choice => choice.Name).ToArray(),
                PlaceholderText = UiLanguage.Get("SequenceUnbound"), HorizontalAlignment = HorizontalAlignment.Stretch
            };
            void Pick(Guid? id)
            {
                instance = instance.Bind(key, id);
                accept.IsEnabled = Ready();
            }
            Control content = field;
            if (LayerEffectField(asset, instance, port, false) is { } descriptor)
            {
                content = ReferencePicker(descriptor, field, choices.Select(item => (Guid?)item.Id).ToArray(), Pick, true);
            }
            else
            {
                field.SelectionChanged += (_, _) => Pick(field.SelectedIndex < 0 ? null : choices[field.SelectedIndex].Id);
            }
            fields.Children.Add(new InspectorRow(port.Label, content));
        }
        if (fields.Children.Count == 0)
        {
            return instance;
        }
        accept.IsDefault = true;
        accept.IsEnabled = Ready();
        actions.Children.AddRange([accept, Button(UiLanguage.Resource("Cancel"), () => dialog.Close(false))]);
        return await dialog.ShowDialog<bool>(Window) && ProjectId == project && revision == Revision &&
            !closing && document == Document && Ready() ? instance : null;
    }

    private void InspectLayerEffect(GraphAsset asset, EffectInstance instance, Guid? clipId)
    {
        foreach (var port in asset.Definition!.Ports.Where(port => port.Kind != LayerEffectPortKind.Value))
        {
            var key = port.Id.ToString("N");
            var choices = LayerEffectChoices(asset, port, clipId).ToArray();
            var current = instance.Bindings.GetValueOrDefault(key);
            var field = new ComboBox
            {
                ItemsSource = choices.Select(choice => choice.Name).ToArray(), Name = "LayerEffectSource",
                SelectedIndex = Array.FindIndex(choices, item => item.Id == current),
                PlaceholderText = UiLanguage.Get("SequenceUnbound"), HorizontalAlignment = HorizontalAlignment.Stretch
            };
            Control content = field;
            if (LayerEffectField(asset, instance, port, false) != null)
            {
                var target = DescribeReference(Document, instance.Id, $"Bindings.{key}");
                content = ReferencePicker(target, field, choices.Select(item => (Guid?)item.Id).ToArray());
            }
            else
            {
                var snapshot = Document;
                var selected = field.SelectedIndex;
                field.SelectionChanged += (_, _) =>
                {
                    if (ReferenceEquals(Document, snapshot) && field.SelectedIndex >= 0 &&
                        choices[field.SelectedIndex].Id is var id && current != id)
                    {
                        SequenceEditor.Commit(sequence =>
                        {
                            var next = TimelineProperties.ChangeEffect(sequence, instance.Id, effect => effect.Bind(key, id));
                            PropertyFrame.Validate(LayerEffectRuntime.Expand(Document with { Sequence = next }).Sequence);
                            return next;
                        });
                        if (ReferenceEquals(Document, snapshot))
                        {
                            field.SelectedIndex = selected;
                        }
                    }
                };
            }
            effects.Children.Add(new InspectorRow(port.Label, content));
        }
    }

    private IEnumerable<(Guid Id, string Name)> LayerEffectChoices(GraphAsset asset, LayerEffectPort port, Guid? clipId)
    {
        switch (port.Kind)
        {
            case LayerEffectPortKind.Music:
                return Document.Sequence.Controllers.Select(controller => (controller.Id, controller.Name));
            case LayerEffectPortKind.Audio:
                return BindingChoices(AssetKind.Audio);
            case LayerEffectPortKind.Notes:
                return BindingChoices(AssetKind.Midi);
            case LayerEffectPortKind.Layer:
                return BindingChoices(AssetKind.Image);
            case LayerEffectPortKind.Texture:
                return Document.Assets.Where(item => SourceCompatibility.Accepts(AssetKind.Image, item.Kind))
                    .Select(item => (item.Id, item.Name));
            case LayerEffectPortKind.Object:
                var definition = asset.Definition!;
                var drivers = definition.Drivers.Values.Concat(definition.Effects.SelectMany(effect => effect.Drivers.Values))
                    .SelectMany(items => items).Concat(definition.Components.SelectMany(component => component.Music.Values));
                if (drivers.FirstOrDefault(driver => driver.Source?.ObjectId == port.Id)?.Source is { } reference)
                {
                    // Reuse the channels selected when creating the driver and avoid targets that would read themselves directly.
                    var self = port.Target.ObjectId == definition.OwnerId && port.Target.Property == reference.Property;
                    return DriverSources().Where(source => source.Address is { } address &&
                            address.Property == reference.Property && (!self || address.ObjectId != clipId))
                        .Select(source => (source.Address!.Value.ObjectId, source.Label));
                }
                var kind = ObjectPort(asset, port)?.ObjectKind ?? ComponentObjectKind.Any;
                return Document.Sequence.Tracks.Select(track => (track.Id, track.Name))
                    .Concat(Document.Sequence.Tracks.SelectMany(track => track.Clips).Select(clip => (clip.Id, clip.Name)))
                    .Concat(Document.Assets.Select(item => (item.Id, item.Name)))
                    .Concat(Document.Resources.Select(item => (item.Id, item.Name)))
                    .Where(item => ComponentObjects.Accepts(kind, Document, item.Id));
            default:
                return [];
        }
    }

    private ScriptPort? ObjectPort(GraphAsset asset, LayerEffectPort port)
    {
        var owner = asset.Definition!.Components.FirstOrDefault(item => item.Id == port.Target.ObjectId);
        return CurrentComponents.FirstOrDefault(schema => schema.ScriptId == owner?.ScriptId)?.Inputs
            .FirstOrDefault(input => input.Type == "Object" && input.Id == port.Target.Property);
    }

    private AssetReferenceField? LayerEffectField(GraphAsset graph, EffectInstance instance, LayerEffectPort port, bool locked)
    {
        var key = port.Id.ToString("N");
        var field = $"Bindings.{key}";
        var current = instance.Bindings.TryGetValue(key, out var value) ? (Guid?)value : null;
        if (port.Kind == LayerEffectPortKind.Object && ObjectPort(graph, port) is { } input)
        {
            var owner = graph.Definition!.Components.Single(item => item.Id == port.Target.ObjectId);
            return ComponentObjectField(owner, input, locked) with
            {
                ObjectId = instance.Id, Field = field, AssetId = current, CanClear = false
            };
        }
        var kind = port.Kind switch
        {
            LayerEffectPortKind.Texture or LayerEffectPortKind.Layer => AssetKind.Image,
            LayerEffectPortKind.Audio => AssetKind.Audio,
            LayerEffectPortKind.Notes => AssetKind.Midi,
            _ => (AssetKind?)null
        };
        return kind is { } type ? new(instance.Id, field, InputTypes(type), current, false)
        {
            Locked = locked, RequiresAudio = type == AssetKind.Audio,
            TimelineSourceKind = port.Kind == LayerEffectPortKind.Texture ? null : type
        } : null;
    }
}
