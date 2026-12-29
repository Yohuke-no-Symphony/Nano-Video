using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Timeline;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly StackPanel mainEffects = new() { Margin = new Thickness(12), Spacing = 6 };
    private StackPanel effects => buildingInspector?.Fields ?? mainEffects;

    private IEnumerable<EffectInstance> InspectorEffects(Track track, Clip? clip)
    {
        foreach (var instance in (clip?.Effects ?? track.Effects).Reverse())
        {
            yield return instance;
        }
        if (clip?.Generator is { } generator)
        {
            yield return generator;
        }
        if (clip is not null && SequenceEditor.TransitionInto(clip.Id) is { } transition)
        {
            yield return transition.Effect;
        }
    }

    private void RefreshEffects(TimelineSelection? target = null)
    {
        effects.Children.Clear();
        var pin = buildingInspector;
        var selection = target ?? SequenceEditor.Selection;
        var track = Document.Sequence.Tracks.FirstOrDefault(item => item.Id == selection.TrackId);
        if (track is null)
        {
            effects.Children.Add(InspectorRow.Description(UiLanguage.Resource("SequenceSelectEffectOwner")));
            return;
        }

        var clip = track.Clips.FirstOrDefault(item => item.Id == selection.ClipId);
        var transition = clip is null ? null : SequenceEditor.TransitionInto(clip.Id);
        var instances = InspectorEffects(track, clip).ToList();
        InspectComponents(track, clip);
        if (instances.Count == 0)
        {
            if (effects.Children.Count == 0)
            {
                effects.Children.Add(InspectorRow.Description(UiLanguage.Resource("SequenceNoEffects")));
            }
            return;
        }

        var active = instances.FirstOrDefault(effect => effect.Id == selection.EffectId) ?? clip?.Generator ?? instances[0];
        if (instances.Count > 1)
        {
            var picker = new ComboBox
            {
                Name = "EffectPicker", HorizontalAlignment = HorizontalAlignment.Stretch,
                ItemsSource = instances.Select(effect => SequenceEditor.EffectTitle(effect)).ToArray(),
                SelectedIndex = instances.IndexOf(active)
            };
            picker.SelectionChanged += (_, _) =>
            {
                if (picker.SelectedIndex < 0 || instances[picker.SelectedIndex].Id == active.Id)
                {
                    return;
                }
                var id = instances[picker.SelectedIndex].Id;
                TimelineSelection next = new(track.Id, clip?.Id, id, transition?.Effect.Id == id ? transition.Id : null);
                if (pin is null)
                {
                    SequenceEditor.Select(next);
                }
                else
                {
                    pin.Selection = next;
                    RefreshPinned(pin);
                }
            };
            effects.Children.Add(picker);
        }

        var first = effects.Children.Count;
        InspectEffect(track, clip, active, transition?.Effect.Id == active.Id ? transition : null);
        if (TimelineProperties.IsLocked(Document.Sequence, track))
        {
            foreach (var child in effects.Children.Skip(first))
            {
                child.IsEnabled = false;
            }
        }
    }

    private void InspectEffect(Track track, Clip? clip, EffectInstance effect, Transition? transition)
    {
        var graph = SequenceEditor.Graph(effect.GraphId);
        var name = SequenceEditor.EffectLabel(effect);
        var remove = clip?.Generator?.Id == effect.Id ? null : WorkbenchIcon.Button("Trash", "SequenceRemoveEffect", () =>
        {
            SequenceEditor.Select(new(track.Id, clip?.Id, effect.Id, transition?.Id));
            SequenceEditor.Delete();
        });
        Section("Effect", name, remove, effects);
        void Update(Func<EffectInstance, EffectInstance> change) =>
            SequenceEditor.Commit(s => TimelineProperties.ChangeEffect(s, effect.Id, change));
        if (clip is not null && clip.Generator?.Id != effect.Id && transition is null)
        {
            SequenceFlag(UiLanguage.Resource("LocalEffect"), effect.Local, value => Update(e => e with { Local = value }), effects);
        }
        if (effect.Material is { } material)
        {
            InspectMaterialInstance(track, clip, effect, material);
            return;
        }
        if (graph is null)
        {
            return;
        }
        var actions = new WrapPanel();
        if (TransitionPresets.NameId(graph) is null)
        {
            actions.Children.Add(Button(UiLanguage.Resource("SequenceEditEffect"), () => SequenceEditor.Open(graph.Id)));
        }
        actions.Children.Add(Button(UiLanguage.Resource("SequenceDuplicate"), () => _ = RunAsync(() =>
        {
            var next = DuplicateGraph(Document, graph.Id, out var copy);
            var sequence = TimelineProperties.ChangeEffect(next.Sequence, effect.Id, e => e with { GraphId = copy });
            Edit(next with { Sequence = sequence });
            SequenceEditor.Open(copy);
            return Task.CompletedTask;
        })));
        effects.Children.Add(actions);
        SequenceFlag(UiLanguage.Resource("SequenceEnable"), effect.Enabled, value => Update(current => current with { Enabled = value }), effects);
        if (transition is not null)
        {
            SequenceNumber(UiLanguage.Resource("SequenceTransitionDuration"), transition.Duration, value => SequenceEditor.Commit(s =>
                TimelineEdit.SetTransition(s, transition.LeftId, transition.RightId, value, effect, SequenceEditor.Ripple)), panel: effects);
        }
        else if (clip?.Generator?.Id != effect.Id)
        {
            SequenceNumber(UiLanguage.Resource("SequenceLocal"), effect.Start, value => Update(current => current with { Start = value }), panel: effects);
            var duration = effect.Duration ?? Math.Max(0, (clip?.Duration ?? SequenceEditor.End) - effect.Start);
            SequenceNumber(UiLanguage.Resource("SequenceDuration"), duration, value => Update(current => current with { Duration = value }), panel: effects);
            if (effect.Duration.HasValue)
            {
                effects.Children.Add(Button(UiLanguage.Resource("SequenceExtend"), () => Update(current => current with { Duration = null })));
            }
        }
        var parameters = TimelineEditorViewModel.Parameters(graph).ToDictionary(port => port.Id);
        foreach (var input in GraphBlackboard.Inputs(graph.Graph))
        {
            var key = input.Id.ToString("N");
            if (parameters.TryGetValue(key, out var port))
            {
                var fields = InspectChannel(new(track, 0, 0, false, clip, effect, port.Id, port.Name, transition),
                    TimelineEditorViewModel.ParameterLabel(graph, port), effects);
                var reset = WorkbenchIcon.Button("Refresh", "BlackboardReset", () => SequenceEditor.ResetInput(effect.Id, input.Id));
                reset.Name = "BlackboardReset";
                reset.IsEnabled = EffectInputs.HasOverride(effect, input.Id);
                Grid.SetColumn(reset, fields.ColumnDefinitions.Count);
                fields.ColumnDefinitions.Add(new(GridLength.Auto));
                fields.Children.Add(reset);
                continue;
            }
            var source = input.Ports.Single().Type switch
            {
                "Notes" => AssetKind.Midi,
                "Audio" => AssetKind.Audio,
                "Layer" => AssetKind.Image,
                _ => (AssetKind?)null
            };
            if (source.HasValue)
            {
                InspectBinding(effect, input.Label, key, BindingChoices(source.Value), input.AssetId, input.Id);
            }
        }
        foreach (var (owner, group, path, id) in GraphReferences.NoteGroups(graph, Document.Graphs))
        {
            AddGroupActions(effects, owner, group, effect, scheme => Update(current =>
            {
                var overrides = new Dictionary<string, NoteGroupScheme>(current.GroupOverrides);
                var key = id.ToString("N");
                if (scheme is null)
                {
                    overrides.Remove(key);
                }
                else
                {
                    overrides[key] = scheme;
                }
                return current with { GroupOverrides = overrides };
            }), graph, path, id);
        }
        foreach (var node in graph.Graph.Nodes)
        {
            IEnumerable<(Guid, string)>? sources = node.Kind switch
            {
                "Midi" => BindingChoices(AssetKind.Midi),
                "Audio" => BindingChoices(AssetKind.Audio),
                "Image" => BindingChoices(AssetKind.Image),
                "LayerProperties" => BindingChoices(AssetKind.Image, false),
                "Marker" => Document.Sequence.Markers.Select(m => (m.Id, m.Name)),
                _ => null
            };
            if (sources is not null)
            {
                var title = NodeLabels.TitleId(node) is { } id ? UiLanguage.Resource(id) : node.Label;
                InspectBinding(effect, title, node.Id.ToString("N"), sources, node.AssetId);
            }
        }
        if (graph.Kind is GraphKind.Generator or GraphKind.Filter)
        {
            InspectBinding(effect, UiLanguage.Resource("SequenceAnchor"), "Anchor", BindingChoices(AssetKind.Image, false));
        }
        if (buildingInspector is null && SequenceEditor.Selection.EffectId.HasValue)
        {
            effects.Children.Add(Button(UiLanguage.Resource("SequenceReturn"), () =>
            {
                SequenceEditor.Select(new(track.Id, clip?.Id));
                Window.ShowPanel(WorkbenchPanel.Properties);
            }));
        }
    }

    private IEnumerable<(Guid Id, string Name)> BindingChoices(AssetKind input, bool includeAssets = true)
    {
        var tracks = Document.Sequence.Tracks.Where(t => t.Kind == TrackKind.Standard).ToArray();
        var trackLabel = UiLanguage.Get("SequenceTrack");
        var clipLabel = UiLanguage.Get("SequenceClip");
        var assetLabel = UiLanguage.Get("Assets");
        foreach (var track in tracks)
        {
            yield return (track.Id, $"{trackLabel} · {track.Name}");
        }
        foreach (var track in tracks)
        {
            foreach (var clip in track.Clips.Where(c => SourceCompatibility.Accepts(input, c)))
            {
                yield return (clip.Id, $"{clipLabel} · {track.Name} / {clip.Name} ({clip.Start:0.###}s)");
            }
        }
        if (!includeAssets)
        {
            yield break;
        }
        foreach (var asset in Document.Assets.Where(a => SourceCompatibility.Accepts(input, a.Kind)))
        {
            yield return (asset.Id, $"{assetLabel} · {asset.Name}");
        }
    }

    private void InspectBinding(EffectInstance effect, UiLabel title, string key,
        IEnumerable<(Guid Id, string Name)> choices, Guid? fallback = null, Guid? inputId = null)
    {
        var sources = choices.ToList();
        var current = effect.Bindings.GetValueOrDefault(key);
        var label = UiLanguage.Get(fallback.HasValue ? "SequenceDefault" : "SequenceUnbound");
        sources.Insert(0, (Guid.Empty, label));
        var selected = sources.FindIndex(item => item.Id == current);
        if (effect.AdditionalBindings.ContainsKey(key))
        {
            var ids = effect.Sources(key);
            var names = sources.Where(item => ids.Contains(item.Id)).Select(item => item.Name);
            selected = sources.Count;
            sources.Add((current, string.Join(" + ", names)));
        }
        else if (selected < 0 || current == Guid.Empty && effect.Bindings.ContainsKey(key))
        {
            var asset = Document.Assets.FirstOrDefault(a => a.Id == current);
            selected = sources.Count;
            sources.Add((current, asset?.Name ?? UiLanguage.Get("SequenceDeleted")));
        }
        var field = new ComboBox
        {
            ItemsSource = sources.Select(item => item.Name).ToArray(),
            SelectedIndex = selected, HorizontalAlignment = HorizontalAlignment.Stretch
        };
        field.SelectionChanged += (_, _) =>
        {
            if (field.SelectedIndex < 0 || field.SelectedIndex == selected)
            {
                return;
            }
            var id = sources[field.SelectedIndex].Id;
            Guid? source = id == Guid.Empty ? null : id;
            if (inputId.HasValue)
            {
                SequenceEditor.BindInput(effect.Id, inputId.Value, source);
            }
            else
            {
                SequenceEditor.Commit(s => TimelineProperties.ChangeEffect(s, effect.Id, e => e.Bind(key, source)));
            }
        };
        effects.Children.Add(new InspectorRow(title, field));
    }
}
