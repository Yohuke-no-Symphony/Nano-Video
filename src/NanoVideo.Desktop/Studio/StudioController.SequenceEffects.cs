using Avalonia.Controls;
using Avalonia.Layout;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private void InspectEffect(Track track, Clip? clip, EffectInstance effect, Transition? transition)
    {
        var graph = SequenceEditor.Graph(effect.GraphId);
        var builtin = !Document.Graphs.Any(g => g.Id == effect.GraphId);
        var name = graph is null ? UiLanguage.Translate("丢失的特效") : builtin ? UiLanguage.Translate(graph.Name) : graph.Name;
        Section("Effect", name, clip?.Generator?.Id == effect.Id ? null : DeleteSelection("移除特效"));
        if (graph is null)
        {
            return;
        }
        void Update(EffectInstance change) =>
            SequenceEditor.Commit(s => TimelineProperties.ChangeEffect(s, effect.Id, _ => change));
        var actions = new WrapPanel();
        if (!builtin)
        {
            actions.Children.Add(Button("编辑特效图", () => OpenGraphFile(graph.Id)));
        }
        actions.Children.Add(Button("复制并替换", () => _ = RunAsync(() =>
        {
            var next = DuplicateGraph(Document, graph.Id, out var copy);
            var sequence = TimelineProperties.ChangeEffect(next.Sequence, effect.Id, e => e with { GraphId = copy });
            Edit(next with { Sequence = sequence });
            OpenGraphFile(copy);
            return Task.CompletedTask;
        })));
        properties.Children.Add(actions);
        SequenceFlag("启用", effect.Enabled, value => Update(effect with { Enabled = value }));
        if (transition is not null)
        {
            SequenceNumber("转场时长", transition.Duration, value => SequenceEditor.Commit(s =>
                TimelineEdit.SetTransition(s, transition.LeftId, transition.RightId, value, effect, SequenceEditor.Ripple)));
        }
        else if (clip?.Generator?.Id != effect.Id)
        {
            SequenceNumber("局部时间", effect.Start, value => Update(effect with { Start = value }));
            var duration = effect.Duration ?? Math.Max(0, (clip?.Duration ?? SequenceEditor.End) - effect.Start);
            SequenceNumber("时长", duration, value => Update(effect with { Duration = value }));
            if (effect.Duration.HasValue)
            {
                properties.Children.Add(Button("延伸至末尾", () => Update(effect with { Duration = null })));
            }
        }
        foreach (var port in TimelineEditorViewModel.Parameters(graph))
        {
            InspectChannel(new(track, 0, 0, false, clip, effect, port.Id, port.Name, transition),
                builtin ? UiLanguage.Translate(port.Name) : port.Name);
        }
        foreach (var node in graph.Graph.Nodes)
        {
            var kind = node.Kind == "GraphInput" ? node.Ports.FirstOrDefault()?.Type : node.Kind;
            IEnumerable<(Guid, string)>? sources = kind switch
            {
                "Notes" when node.Kind == "GraphInput" => BindingChoices(AssetKind.Midi),
                "Midi" => BindingChoices(AssetKind.Midi),
                "Audio" => BindingChoices(AssetKind.Audio),
                "Layer" when node.Kind == "GraphInput" && !node.Settings.ContainsKey("Role") =>
                    BindingChoices(AssetKind.Image),
                "Image" => BindingChoices(AssetKind.Image),
                "LayerProperties" => BindingChoices(AssetKind.Image, false),
                "Marker" => Document.Sequence.Markers.Select(m => (m.Id, m.Name)),
                _ => null
            };
            if (sources is not null)
            {
                InspectBinding(effect, node.Label, node.Id.ToString("N"), sources, node.AssetId);
            }
        }
        if (graph.Kind is GraphKind.Generator or GraphKind.Filter)
        {
            InspectBinding(effect, UiLanguage.Translate("焦点来源"), "Anchor", BindingChoices(AssetKind.Image, false));
        }
        properties.Children.Add(Button("返回片段或轨道", () => SequenceEditor.Select(new(track.Id, clip?.Id))));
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

    private void InspectBinding(EffectInstance effect, string title, string key,
        IEnumerable<(Guid Id, string Name)> choices, Guid? fallback = null)
    {
        var sources = choices.ToList();
        var current = effect.Bindings.GetValueOrDefault(key);
        var label = fallback.HasValue ? "使用图默认值" : "未指定";
        sources.Insert(0, (Guid.Empty, UiLanguage.Translate(label)));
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
            sources.Add((current, asset?.Name ?? UiLanguage.Translate("来源已移除")));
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
            SequenceEditor.Commit(s =>
                TimelineProperties.ChangeEffect(s, effect.Id, e => e.Bind(key, id == Guid.Empty ? null : id)));
        };
        properties.Children.Add(new InspectorRow(title, field));
    }
}
