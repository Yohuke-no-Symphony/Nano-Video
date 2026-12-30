using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Effects;

internal sealed partial class LayerEffectEditorViewModel
{
    private void Refresh()
    {
        if (!ready)
        {
            return;
        }
        InvalidatePreview();
        var document = file.Document;
        try
        {
            var title = Name?.Trim() ?? "";
            if (title.EndsWith(".nvgraph", StringComparison.OrdinalIgnoreCase))
            {
                title = title[..^8].Trim();
            }
            if (title.Length == 0 || title.EndsWith('.') || title.Any(c => char.IsControl(c) || "\\/:*?\"<>|".Contains(c)))
            {
                throw new InvalidOperationException(UiLanguage.Get("GraphInvalidName"));
            }
            if (document.Graphs.Any(graph => graph.Name.Equals(title, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException(UiLanguage.Get("GraphNameTaken"));
            }
            var draft = asset with { Name = title };
            var selected = Steps.Where(step => step.Included).ToArray();
            LayerEffectPlan result;
            if (source != null)
            {
                var selection = new LayerEffectSelection(selected.Select(step => step.ComponentId).OfType<Guid>().ToArray(),
                    selected.Where(step => step.Effect != null).Select(step => step.Effect!.Id).ToArray(),
                    selected.Select(step => step.Driver).OfType<string>().ToArray(),
                    selected.Select(step => step.Curve).OfType<string>().ToArray());
                result = LayerEffectBuilder.Extract(document, source.Id, draft, selection, schemas);
                if (Associate)
                {
                    _ = result.Apply(true);
                }
            }
            else
            {
                var sample = Sample(document, selected);
                result = LayerEffectBuilder.Compose(document, draft, sample, LayerEffectSelection.From(sample), schemas);
            }
            var defaults = new List<LayerEffectValue>();
            foreach (var node in result.Asset.Graph.Nodes)
            {
                if (GraphInputDefaults.TryGet(node, out var value))
                {
                    var current = edits.GetValueOrDefault(node.Label, value);
                    defaults.Add(new(node, value.Count == current.Count ? current : value, SetValue) { ReadOnly = IsExtraction });
                }
            }
            Values = [.. defaults];
            Plan = WithDefaults(result);
            Summary = Describe(Plan);
            Status = "";
        }
        catch (Exception error) when (error is InvalidOperationException or InvalidDataException or ArgumentException or
            OverflowException or System.Text.Json.JsonException)
        {
            Plan = null;
            Summary = "";
            Values = [];
            Status = error.Message;
        }
    }

    private string Describe(LayerEffectPlan result)
    {
        var ports = result.Asset.Definition?.Ports.Where(port => port.Kind != LayerEffectPortKind.Value)
            .Select(port => port.Label).ToArray() ?? [];
        var lines = new List<string>();
        if (ports.Length > 0)
        {
            lines.Add(UiLanguage.Format("LayerEffectExternal", string.Join(" · ", ports)));
        }
        if (source != null)
        {
            var kept = Steps.Where(step => !step.Included).Select(step => step.Title).ToArray();
            lines.Add(Associate ? UiLanguage.Get("LayerEffectPreserve") : UiLanguage.Get("LayerEffectUnchanged"));
            if (Associate && kept.Length > 0)
            {
                lines.Add(string.Join(" · ", kept));
            }
        }
        else
        {
            lines.Add(UiLanguage.Get(result.Selection.Empty ? "LayerEffectPassthrough" : "LayerEffectTryPicture"));
        }
        return string.Join(Environment.NewLine, lines);
    }

    private Clip Sample(ProjectDocument project, LayerEffectStep[] selected)
    {
        var components = new List<ScriptComponent>();
        var drivers = new Dictionary<string, List<PropertyDriver>>();
        foreach (var connection in Connections)
        {
            connection.Compose(components, drivers);
        }
        var duration = Math.Max(1, project.Sequence.Tracks.SelectMany(track => track.Clips)
            .Select(clip => clip.End).DefaultIfEmpty(0).Max());
        var image = ImageIndex > 0 && ImageIndex <= images.Length ? images[ImageIndex - 1] : null;
        return new(sampleId, Name, image == null ? ClipKind.Shape : ClipKind.Image, 0, duration)
        {
            AssetId = image?.Id,
            Box = new(project.Width, project.Height, ImageFit.Contain),
            Shape = image == null ? new() { Fill = 0xFF719CAC } : null,
            Effects = selected.Select(step => step.Effect!).ToArray(),
            Components = [.. components],
            Drivers = drivers.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray())
        };
    }

    private void SetValue(LayerEffectValue item)
    {
        if (Plan != null && source == null && Values.Contains(item))
        {
            InvalidatePreview();
            edits[item.Title] = item.Value;
            Plan = WithDefaults(Plan);
        }
    }

    private LayerEffectPlan WithDefaults(LayerEffectPlan result)
    {
        if (source != null || edits.Count == 0)
        {
            return result;
        }
        var values = Values.Where(field => edits.ContainsKey(field.Title)).ToDictionary(field => field.Id, field => field.Value);
        var graph = result.Asset.Graph;
        var nodes = graph.Nodes.Select(node =>
        {
            if (!values.TryGetValue(node.Id, out var value))
            {
                return node;
            }
            if (value.Count is 3 or 4)
            {
                return node with { Settings = new(node.Settings) { ["Default"] = GraphInputDefaults.Format(value) } };
            }
            var port = node.Ports[0];
            return node with
            {
                Ports = [value.Count == 1 ? port with { DefaultValue = value.Scalar } :
                    port with { VectorDefaultValue = value.Vector }]
            };
        });
        return result with { Asset = result.Asset with { Graph = graph with { Nodes = [.. nodes] } } };
    }

    internal ProjectDocument PreviewDocument()
    {
        var result = Plan ?? throw new InvalidOperationException(Status);
        if (source != null)
        {
            return result.Apply(true);
        }
        var document = result.Apply(false);
        var clip = result.Source with { Components = [], Drivers = [], Effects = [result.Instance] };
        var track = new Track(Guid.NewGuid(), clip.Name, TrackKind.Standard) { Clips = [clip] };
        var sequence = document.Sequence with
        {
            Tracks = [track, .. document.Sequence.Tracks.Select(item => item with { Visible = false, Solo = false })]
        };
        var preview = document with { Sequence = sequence };
        PropertyFrame.Validate(LayerEffectRuntime.Expand(preview).Sequence);
        return preview;
    }
}
