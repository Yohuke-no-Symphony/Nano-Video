using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Scripting;
using NanoVideo.Timeline;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private StackPanel effects => properties;

    private IEnumerable<EffectInstance> InspectorEffects(Track track, Clip? clip)
    {
        if (clip is not null && SequenceEditor.TransitionInto(clip.Id) is { } transition)
        {
            yield return transition.Effect;
        }
        foreach (var instance in (clip?.Effects ?? track.Effects).Reverse())
        {
            yield return instance;
        }
        if (clip?.Generator is { } generator)
        {
            yield return generator;
        }
    }

    private IEnumerable<InspectorCard> InspectEffectCards(Track track, Clip? clip)
    {
        var owner = clip?.Id ?? track.Id;
        var cut = clip is null ? null : SequenceEditor.TransitionInto(clip.Id);
        var editable = !TimelineProperties.IsLocked(Document.Sequence, track);
        foreach (var effect in InspectorEffects(track, clip))
        {
            var transition = cut?.Effect.Id == effect.Id ? cut : null;
            var graph = SequenceEditor.Graph(effect.GraphId);
            var descriptor = ComponentCatalog.Get(effect.Role);
            var icon = transition is not null || effect.Stage == ComponentStage.Transition
                ? "Transition" : effect.Material is not null ? "SourceGrid" : "Effect";
            var materialSlot = effect.Role is EffectRole.ContentMaterial or EffectRole.MaterialEffect;
            var title = materialSlot ? UiLanguage.Resource(descriptor.LabelId) : SequenceEditor.EffectLabel(effect);
            var summary = effect.MissingDependency ? UiLanguage.Get("ComponentNeedContent")
                : materialSlot && effect.Material is not null ? SequenceEditor.EffectTitle(effect)
                : effect.Parameters.Count > 0 ? $"{effect.Parameters.First().Value:0.###}"
                : TimelineRange.Format(transition?.Duration ?? effect.Duration ?? (clip?.Duration ?? SequenceEditor.End) - effect.Start);
            var card = CreateCard(effect.Id, "Effect", icon, title, summary,
                () => InspectEffect(track, clip, effect, transition, graph));
            if (!effect.MissingDependency)
            {
                ToggleCard(card, effect.Enabled, value => SequenceEditor.Commit(sequence =>
                    TimelineProperties.ChangeEffect(sequence, effect.Id, item => item with { Enabled = value })), "EffectEnabled");
            }
            var generator = clip?.Generator?.Id == effect.Id;
            if (clip is not null && effect.MissingDependency)
            {
                AddInspectorMenu(card, "Relink", "MaterialRebind", () =>
                    SequenceEditor.Commit(s => ClipComponents.Rebind(s, clip.Id, effect.Id)),
                    editable && descriptor.Compatible(clip.Kind));
            }
            else
            {
                if (descriptor.Graph.HasValue && graph is not null && !UsesOnlyMaterial(effect))
                {
                    ComponentGraphActions(card, effect, graph, editable);
                }
                if (effect.Duration.HasValue && (UsesOnlyMaterial(effect) ||
                    !generator && transition is null && effect.Role is not (EffectRole.Entrance or EffectRole.Exit)))
                {
                    AddInspectorMenu(card, "Timeline", "SequenceExtend", () => SequenceEditor.Commit(s =>
                        TimelineProperties.ChangeEffect(s, effect.Id, item => item with { Duration = null })), editable);
                }
            }
            if (generator)
            {
                yield return card;
                continue;
            }
            AddInspectorMenu(card, "Trash", "SequenceRemoveEffect", () => _ = RunAsync(() =>
            {
                SequenceEditor.Commit(s => transition is null ? ClipComponents.Remove(s, owner, effect.Id, ScriptRules)
                    : TimelineEdit.SetTransition(s, transition.LeftId, transition.RightId, 0, transition.Effect, SequenceEditor.Ripple));
                return Task.CompletedTask;
            }), editable);
            yield return card;
        }
    }

    private static bool UsesOnlyMaterial(EffectInstance effect) =>
        effect.Material is not null && effect.Role != EffectRole.VisualEffect;

    private void InspectEffect(Track track, Clip? clip, EffectInstance effect, Transition? transition, GraphAsset? graph)
    {
        void Update(Func<EffectInstance, EffectInstance> change) =>
            SequenceEditor.Commit(s => TimelineProperties.ChangeEffect(s, effect.Id, change));
        var descriptor = ComponentCatalog.Get(effect.Role);
        if (clip is not null && effect.MissingDependency)
        {
            effects.Children.Add(InspectorRow.Description(UiLanguage.Resource("ComponentNeedContent")));
            return;
        }
        if (clip is not null && clip.Generator?.Id != effect.Id && transition is null && descriptor.CanChangeSpace)
        {
            SequenceFlag(UiLanguage.Resource("LocalEffect"), effect.Local, value =>
                SequenceEditor.Commit(s => ClipComponents.SetSpace(s, effect.Id, value)), effects);
        }
        if (effect.Material is { } material)
        {
            InspectMaterialSlot(track, effect, material);
        }
        else if (effect.Role is EffectRole.ContentMaterial or EffectRole.MaterialEffect or EffectRole.VisualEffect)
        {
            effects.Children.Add(MaterialSlot(effect.Id, nameof(MaterialInstance.MaterialId), "ComponentMaterial"));
        }
        if (descriptor.Graph is { } kind && !UsesOnlyMaterial(effect))
        {
            InspectComponentGraph(effect, graph, graph?.Kind ?? kind);
        }
        if (transition is not null)
        {
            SequenceNumber(UiLanguage.Resource("SequenceTransitionDuration"), transition.Duration, value => SequenceEditor.Commit(s =>
                TimelineEdit.SetTransition(s, transition.LeftId, transition.RightId, value, effect, SequenceEditor.Ripple)), panel: effects);
        }
        else if (effect.Role is EffectRole.Entrance or EffectRole.Exit)
        {
            SequenceNumber(UiLanguage.Resource("SequenceTransitionDuration"), effect.Duration ?? 0,
                value => Update(current => current with { Duration = value }), panel: effects);
        }
        else if (clip?.Generator?.Id != effect.Id)
        {
            SequenceNumber(UiLanguage.Resource("SequenceLocal"), effect.Start, value => Update(current => current with { Start = value }), panel: effects);
            var duration = effect.Duration ?? Math.Max(0, (clip?.Duration ?? SequenceEditor.End) - effect.Start);
            SequenceNumber(UiLanguage.Resource("SequenceDuration"), duration, value => Update(current => current with { Duration = value }), panel: effects);
        }
        InspectDeclaredFields();
        var supportsTiming = effect.Material is not null || effect.Role == EffectRole.ShaderGraph ||
            graph?.Graph.Nodes.Any(n => n.Kind.StartsWith("TextCue", StringComparison.Ordinal) ||
                n.Kind is "TextTiming" or "Shader" or "ApplyMaterial" or "Code" or "Draw" or "Subgraph") == true;
        if (effect.Bindings.ContainsKey("TextTiming") || supportsTiming && Document.Sequence.Tracks.Any(ComponentObjects.IsTextTrack))
        {
            var tracks = Document.Sequence.Tracks.Where(ComponentObjects.IsTextTrack);
            var sources = tracks.Select(t => (t.Id, $"{UiLanguage.Get("SequenceTrack")} · {t.Name}"))
                .Concat(tracks.SelectMany(t => t.Clips.Where(ComponentObjects.IsTextClip)
                    .Select(c => (c.Id, $"{UiLanguage.Get("SequenceClip")} · {t.Name} / {c.Name} ({c.Start:0.###}s)"))));
            InspectBinding(effect, UiLanguage.Resource("TextTimingSource"), "TextTiming", sources);
        }

        void InspectDeclaredFields()
        {
            // Even without numeric parameters, a role editor can expose actions for this instance.
            if (descriptor.Parameters.Length == 0 && InspectorVersion?.AvailableEditors.Inspectors.HasRegistrations != true)
            {
                return;
            }
            void RenderField(Panel panel, string property, UiLabel label) =>
                InspectChannel(new(track, 0, 0, false, clip, effect, property, label.ToString()), label, panel);
            InspectBuiltinEditor(effects, track, clip, effect, effect.Role.ToString(), RenderField, () =>
            {
                foreach (var parameter in descriptor.Parameters)
                {
                    RenderField(effects, parameter.Key, UiLanguage.Resource(parameter.LabelId));
                }
            });
        }
        if (graph is null || UsesOnlyMaterial(effect))
        {
            return;
        }
        if (effect.Role is EffectRole.ScriptMachine or EffectRole.PropertyGraph)
        {
            effects.Children.Add(InspectorRow.Description(UiLanguage.Resource("LogicOutputHelp")));
            foreach (var output in Subgraphs.Ports(graph).Where(p => p.IsOutput))
            {
                effects.Children.Add(new InspectorRow(output.Name, Label(output.Type)));
            }
        }
        var parameters = TimelineEditorViewModel.Parameters(graph).ToDictionary(port => port.Id);
        if (graph.Definition != null)
        {
            InspectLayerEffect(graph, effect, clip?.Id);
        }
        foreach (var input in GraphBlackboard.Inputs(graph.Graph))
        {
            var key = input.Id.ToString("N");
            if (parameters.TryGetValue(key, out var port))
            {
                var fields = InspectChannel(new(track, 0, 0, false, clip, effect, port.Id, port.Name, transition),
                    TimelineEditorViewModel.ParameterLabel(graph, port), effects);
                var reset = WorkbenchIcon.Button("Refresh", "EffectInputResetAll", () => SequenceEditor.ResetInput(effect.Id, input.Id));
                reset.Name = "BlackboardReset";
                reset.IsEnabled = EffectInputs.HasOverride(effect, input.Id);
                var menu = new MenuFlyout();
                menu.Items.Add(WorkbenchMenu.Item("Refresh", UiLanguage.Get("EffectInputRestore"),
                    () => Update(item => EffectInputs.RestoreDefault(graph, item, input.Id)),
                    effect.Parameters.ContainsKey(key) || effect.VectorParameters.ContainsKey(key) ||
                    effect.ExtendedParameters?.ContainsKey(key) == true));
                menu.Items.Add(WorkbenchMenu.Item("Link", UiLanguage.Get("EffectInputUnbind"),
                    () => Update(item => EffectInputs.ClearBinding(graph, item, input.Id)), effect.Drivers.ContainsKey(key)));
                menu.Items.Add(WorkbenchMenu.Item("Keyframe", UiLanguage.Get("EffectInputRemoveAnimation"),
                    () => Update(item => EffectInputs.RemoveAnimation(graph, item, input.Id)),
                    effect.Curves.Any(curve => curve.Property == key)));
                var more = WorkbenchIcon.Button("More", "EffectInputOptions", () => { });
                more.Name = "EffectInputOptions";
                more.Flyout = menu;
                more.IsEnabled = reset.IsEnabled;
                Grid.SetColumn(more, fields.ColumnDefinitions.Count);
                fields.ColumnDefinitions.Add(new(GridLength.Auto));
                fields.Children.Add(more);
                Grid.SetColumn(reset, fields.ColumnDefinitions.Count);
                fields.ColumnDefinitions.Add(new(GridLength.Auto));
                fields.Children.Add(reset);
                continue;
            }
            if (input.Ports[0].Type == "Vector4" && GraphInputDefaults.TryGet(input, out var initial))
            {
                InspectShaderVector(track, clip, graph, input, effect, initial);
                continue;
            }
            if (input.Ports[0].Type == "Texture2D")
            {
                var items = Document.Assets.Where(a => a.Kind is AssetKind.Image or AssetKind.Video);
                InspectBinding(effect, input.Label, key, items.Select(a => (a.Id, a.Name)), input.AssetId, true, graph);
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
                InspectBinding(effect, input.Label, key, BindingChoices(source.Value), input.AssetId, true, graph);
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
                "Marker" or "OnMarker" or "VfxMarker" => Document.Sequence.Markers.Select(m => (m.Id, m.Name)),
                "OnBeat" => Document.Sequence.Controllers.Select(c => (c.Id, c.Name)),
                _ => null
            };
            if (sources is not null)
            {
                var title = NodeLabels.TitleId(node) is { } id ? UiLanguage.Resource(id) : node.Label;
                InspectBinding(effect, title, node.Id.ToString("N"), sources, node.AssetId, node.Kind is "Midi" or "Audio" or "Image");
            }
        }
        if (graph.Kind is GraphKind.Generator or GraphKind.Filter)
        {
            InspectBinding(effect, UiLanguage.Resource("SequenceAnchor"), "Anchor", BindingChoices(AssetKind.Image, false));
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
        IEnumerable<(Guid Id, string Name)> choices, Guid? fallback = null, bool acceptsAssets = false,
        GraphAsset? blackboard = null)
    {
        var sources = choices.ToList();
        var current = effect.Bindings.GetValueOrDefault(key);
        var label = UiLanguage.Get(blackboard != null || fallback.HasValue ? "SequenceDefault" : "SequenceUnbound");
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
            var missing = blackboard != null && current == Guid.Empty ? "SequenceUnbound" : "SequenceDeleted";
            sources.Add((current, asset?.Name ?? UiLanguage.Get(missing)));
        }
        var field = new ComboBox
        {
            ItemsSource = sources.Select(item => item.Name).ToArray(),
            SelectedIndex = selected, HorizontalAlignment = HorizontalAlignment.Stretch
        };
        if (acceptsAssets)
        {
            var target = DescribeReference(Document, effect.Id, $"Bindings.{key}");
            var options = sources.Select(source => source.Id == Guid.Empty ? (Guid?)null : source.Id).ToArray();
            var picker = ReferencePicker(target, field, options);
            if (blackboard != null && Guid.TryParse(key, out var input))
            {
                var snapshot = Document;
                void Change(Func<EffectInstance, EffectInstance> edit)
                {
                    if (ReferenceEquals(Document, snapshot) && !target.Locked)
                    {
                        SequenceEditor.Commit(s => TimelineProperties.ChangeEffect(s, effect.Id, edit));
                    }
                }
                picker.ContextMenu ??= new ContextMenu();
                picker.ContextMenu.Items.Add(WorkbenchMenu.Item("Refresh", UiLanguage.Get("SequenceDefault"),
                    () => Change(item => EffectInputs.RestoreDefault(blackboard, item, input)),
                    !target.Locked && EffectInputs.HasOverride(effect, input)));
                picker.ContextMenu.Items.Add(WorkbenchMenu.Item("Link", UiLanguage.Get("EffectInputDisconnect"),
                    () => Change(item => EffectInputs.ClearBinding(blackboard, item, input)),
                    !target.Locked && (!effect.Bindings.ContainsKey(key) || current != Guid.Empty)));
            }
            var row = new InspectorRow(title, picker);
            effects.Children.Add(row);
            VariableBinding(row, effect.Id, key);
            return;
        }
        field.SelectionChanged += (_, _) =>
        {
            if (field.SelectedIndex < 0 || field.SelectedIndex == selected)
            {
                return;
            }
            var id = sources[field.SelectedIndex].Id;
            Guid? source = id == Guid.Empty ? null : id;
            SequenceEditor.Commit(s => TimelineProperties.ChangeEffect(s, effect.Id, e => e.Bind(key, source)));
        };
        effects.Children.Add(new InspectorRow(title, field));
    }
}
