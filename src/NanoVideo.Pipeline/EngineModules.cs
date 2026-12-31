using System.Collections.Frozen;
using NanoVideo.Core;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Rendering;

namespace NanoVideo.Pipeline;

/// <summary>Composes the shipped assemblies once per host. No project or session state belongs here.</summary>
public sealed class EngineModules
{
    private static readonly Lazy<EngineModules> defaults = new(() =>
        new(NodeCatalog.Kinds, ComponentCatalog.All, GraphPresets.All, MusicRenderer.Catalog));

    internal EngineModules(IReadOnlyDictionary<string, string> nodes, IReadOnlyList<ComponentDescriptor> components,
        IReadOnlyList<GraphAsset> presets, ModuleCatalog<string, MusicRenderer> music)
    {
        foreach (var definition in MusicVisual.Catalog.All)
        {
            if (!nodes.ContainsKey(definition.Kind) || !music.TryGet(definition.Kind, out var renderer) ||
                renderer.Definition != definition)
            {
                throw new InvalidOperationException($"Missing node or renderer for '{definition.Kind}'.");
            }
        }
        Nodes = nodes;
        Components = components;
        Presets = presets;
        Music = music;
    }

    public static EngineModules LoadDefaults() => defaults.Value;

    public RigRenderer Rigs { get; } = new();

    public IReadOnlyDictionary<string, string> Nodes { get; }
    public IReadOnlyList<ComponentDescriptor> Components { get; }
    public IReadOnlyList<GraphAsset> Presets { get; }
    public ModuleCatalog<string, MusicRenderer> Music { get; }

    /// <summary>Builds an independent catalog with additional precompiled music layers.</summary>
    public EngineModules WithMusic(string module, params MusicRenderer[] renderers)
    {
        var music = new ModuleCatalog<string, MusicRenderer>(entry => entry.Definition.Kind,
            ("Registered", Music.All), (module, renderers));
        var nodes = new ModuleCatalog<string, KeyValuePair<string, string>>(entry => entry.Key,
            ("Registered", Nodes), (module, renderers.Select(entry =>
                KeyValuePair.Create(entry.Definition.Kind, entry.Definition.Kind))));
        return new(nodes.All.ToFrozenDictionary(), Components, Presets, music);
    }

    public VisualNode CreateNode(string kind, double x, double y)
    {
        if (Music.TryGet(kind, out var renderer))
        {
            return new(Guid.NewGuid(), kind, Nodes[kind], x, y)
            {
                Ports = renderer.Definition.Ports().Select(item => item.Port).ToArray(), Color = 0
            };
        }
        return NodeCatalog.Create(kind, x, y);
    }

    internal GraphAsset? Resolve(ProjectDocument document, Guid id) =>
        document.Graphs.FirstOrDefault(graph => graph.Id == id) ?? Presets.FirstOrDefault(graph => graph.Id == id);
}
