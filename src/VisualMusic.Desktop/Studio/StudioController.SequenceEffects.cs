using Avalonia.Controls;
using Avalonia.Layout;
using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Timeline;
using VisualMusic.Desktop.Workbench;
using VisualMusic.Timeline;
using static VisualMusic.Desktop.Studio.StudioUi;

namespace VisualMusic.Desktop.Studio;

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
        var tracks = Document.Sequence.Tracks;
        foreach (var node in graph.Graph.Nodes)
        {
            var kind = node.Kind == "GraphInput" ? node.Ports.FirstOrDefault()?.Type : node.Kind;
            IEnumerable<(Guid, string)>? sources = kind switch
            {
                "Notes" or "Midi" => tracks.Where(t => t.Kind == TrackKind.Midi).Select(t => (t.Id, t.Name)),
                "Audio" => tracks.Where(t => t.Kind == TrackKind.Audio).Select(t => (t.Id, t.Name)),
                "Image" => Document.Assets.Where(a => a.Kind == AssetKind.Image).Select(a => (a.Id, a.Name)),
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
            InspectBinding(effect, UiLanguage.Translate("焦点来源"), "Anchor", tracks.Where(t => t.Kind == TrackKind.Visual)
                .Select(t => (t.Id, t.Name)));
        }
        properties.Children.Add(Button("返回片段或轨道", () => SequenceEditor.Select(new(track.Id, clip?.Id))));
    }

    private void InspectBinding(EffectInstance effect, string title, string key,
        IEnumerable<(Guid Id, string Name)> choices, Guid? fallback = null)
    {
        var sources = choices.ToList();
        var current = effect.Bindings.GetValueOrDefault(key, fallback ?? Guid.Empty);
        var label = fallback.HasValue ? "使用图默认值" : "未指定";
        sources.Insert(0, (Guid.Empty, UiLanguage.Translate(label)));
        if (current != Guid.Empty && sources.All(item => item.Id != current))
        {
            var asset = Document.Assets.FirstOrDefault(a => a.Id == current);
            sources.Add((current, asset?.Name ?? UiLanguage.Translate("来源已移除")));
        }
        var field = new ComboBox
        {
            ItemsSource = sources.Select(item => item.Name).ToArray(),
            SelectedIndex = sources.FindIndex(item => item.Id == current), HorizontalAlignment = HorizontalAlignment.Stretch
        };
        field.SelectionChanged += (_, _) =>
        {
            if (field.SelectedIndex < 0)
            {
                return;
            }
            var id = sources[field.SelectedIndex].Id;
            var bindings = new Dictionary<string, Guid>(effect.Bindings);
            if (id == Guid.Empty)
            {
                bindings.Remove(key);
            }
            else
            {
                bindings[key] = id;
            }
            SequenceEditor.Commit(s =>
                TimelineProperties.ChangeEffect(s, effect.Id, e => e with { Bindings = bindings }));
        };
        properties.Children.Add(new InspectorRow(title, field));
    }
}
