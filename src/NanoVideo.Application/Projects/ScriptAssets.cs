using NanoVideo.Core.Graph;
using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public static class ScriptAssets
{
    /// <summary>Registers scripts embedded in graph files or clipboard data as project assets. Registered sources take precedence over node snapshots.</summary>
    public static ProjectDocument Normalize(ProjectDocument doc)
    {
        if (doc.Scripts is null)
        {
            throw new InvalidDataException(LanguageCatalog.Get("ScriptAssetTableMissing"));
        }
        var scripts = new Dictionary<Guid, ScriptAsset>();
        foreach (var asset in doc.Scripts)
        {
            Validate(asset);
            if (!scripts.TryAdd(asset.Id, asset))
            {
                throw new InvalidDataException(LanguageCatalog.Get("ScriptAssetDuplicateId"));
            }
        }
        NodeGraph Bind(NodeGraph graph)
        {
            if (graph.Nodes is null || graph.Connections is null)
            {
                throw new InvalidDataException(LanguageCatalog.Get("ScriptAssetIncompleteGraph"));
            }

            VisualNode[]? updated = null;
            for (var i = 0; i < graph.Nodes.Length; i++)
            {
                var node = graph.Nodes[i]
                    ?? throw new InvalidDataException(LanguageCatalog.Get("ScriptAssetMissingNode"));
                // Function nodes store the selected HLSL function's inputs and outputs independently of the file's entry ports.
                if (node.Kind == "ShaderFunction")
                {
                    if (node.ScriptId is { } source && scripts.TryGetValue(source, out var shader) && shader.Kind != "Shader")
                    {
                        throw new InvalidDataException(LanguageCatalog.Format("ScriptAssetTypeMismatch", node.Label));
                    }
                    continue;
                }
                if (node.ScriptId is null && (node.Kind is not ("Code" or "Draw" or "Shader") ||
                    string.IsNullOrWhiteSpace(node.Source)))
                {
                    continue;
                }

                var id = node.ScriptId ?? node.Id;
                if (!scripts.TryGetValue(id, out var script))
                {
                    if (string.IsNullOrWhiteSpace(node.Source) || node.Ports is null)
                    {
                        throw new InvalidDataException(LanguageCatalog.Format("ScriptAssetMissingSource", node.Label));
                    }
                    script = new(id, node.Kind, string.IsNullOrWhiteSpace(node.Label) ? node.Kind : node.Label,
                        node.Source, [.. node.Ports]);
                    Validate(script);
                    scripts.Add(id, script);
                }
                if (node.Kind != script.Kind)
                {
                    throw new InvalidDataException(LanguageCatalog.Format("ScriptAssetTypeMismatch", node.Label));
                }
                if (node.ScriptId != id || node.Source != script.Source || node.Ports is null ||
                    !node.Ports.SequenceEqual(script.Ports))
                {
                    updated ??= [.. graph.Nodes];
                    updated[i] = node with { ScriptId = id, Source = script.Source, Ports = [.. script.Ports] };
                }
            }

            return updated is null ? graph : graph with { Nodes = updated };
        }
        var main = doc.Graph is null ? null : Bind(doc.Graph);
        if (main != doc.Graph)
        {
            doc = doc with { Graph = main };
        }
        for (var i = 0; i < doc.Graphs.Length; i++)
        {
            var item = doc.Graphs[i];
            var graph = Bind(item.Graph);
            if (graph != item.Graph)
            {
                var graphs = doc.Graphs.ToArray();
                graphs[i] = item with { Graph = graph };
                doc = doc with { Graphs = graphs };
            }
        }
        if (scripts.Count != doc.Scripts.Length)
        {
            doc = doc with { Scripts = scripts.Values.ToArray() };
        }
        return doc;
    }

    public static ProjectDocument Add(ProjectDocument doc, ScriptAsset asset, Guid folderId)
    {
        doc = Normalize(doc);
        Validate(asset);
        if (doc.Scripts.Any(item => item.Id == asset.Id))
        {
            throw new InvalidDataException(LanguageCatalog.Get("ScriptAssetIdTaken"));
        }
        var added = doc with { Scripts = [.. doc.Scripts, asset] };
        return AssetFolders.MoveScript(added, asset.Id, folderId);
    }

    public static ProjectDocument Update(ProjectDocument doc, ScriptAsset asset)
    {
        doc = Normalize(doc);
        Validate(asset);
        var previous = Find(doc, asset.Id);
        if (previous.Kind != asset.Kind)
        {
            throw new InvalidDataException(LanguageCatalog.Get("ScriptAssetTypeImmutable"));
        }
        if (previous == asset)
        {
            return doc;
        }

        NodeGraph UpdateNodes(NodeGraph graph)
        {
            if (!graph.Nodes.Any(node => node.ScriptId == asset.Id))
            {
                return graph;
            }
            return graph with
            {
                Nodes = graph.Nodes.Select(node => node.ScriptId == asset.Id && node.Kind != "ShaderFunction" ? node with
                {
                    Label = node.Label == previous.Label ? asset.Label : node.Label,
                    Source = asset.Source, Ports = [.. asset.Ports]
                } : node).ToArray()
            };
        }

        return Normalize(doc with
        {
            Graph = doc.Graph is null ? null : UpdateNodes(doc.Graph),
            Graphs = doc.Graphs.Select(g => g with { Graph = UpdateNodes(g.Graph) }).ToArray(),
            Scripts = doc.Scripts.Select(item => item.Id == asset.Id ? asset : item).ToArray()
        });
    }

    public static ProjectDocument Delete(ProjectDocument doc, Guid id)
    {
        doc = Normalize(doc);
        var asset = Find(doc, id);
        if (ProjectReferences.Nodes(doc).Any(node => node.ScriptId == id) || ResourceReferences.IsReferenced(doc, id))
        {
            throw new InvalidDataException(LanguageCatalog.Format("ScriptAssetInUse", asset.Label));
        }
        return doc with
        {
            Scripts = doc.Scripts.Where(item => item.Id != id).ToArray(),
            ScriptFolderIds = doc.ScriptFolderIds.Remove(id)
        };
    }

    internal static ScriptAsset Find(ProjectDocument doc, Guid id) =>
        doc.Scripts.FirstOrDefault(script => script.Id == id)
            ?? throw new InvalidDataException(LanguageCatalog.Get("ScriptAssetNotFound"));

    private static void Validate(ScriptAsset asset)
    {
        if (asset is null || asset.Id == Guid.Empty || asset.Kind is not ("Code" or "Draw" or "Shader") ||
            string.IsNullOrWhiteSpace(asset.Label) || asset.Source is null || asset.Ports is null ||
            asset.Ports.Any(port => port is null))
        {
            throw new InvalidDataException(LanguageCatalog.Get("ScriptAssetInvalid"));
        }
    }
}
