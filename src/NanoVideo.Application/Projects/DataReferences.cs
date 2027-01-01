using System.Text.Json.Nodes;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

internal static class DataReferences
{
    public static IEnumerable<Guid> Enumerate(ProjectResource resource)
    {
        var ids = new HashSet<Guid>();
        Rewrite(resource.Source, id =>
        {
            ids.Add(id);
            return id;
        });
        return ids;
    }

    public static IEnumerable<Guid> Enumerate(SettingsValues settings)
    {
        var ids = new HashSet<Guid>();
        foreach (var page in settings.Pages.Values)
        {
            RewriteSettings(page.GetRawText(), id =>
            {
                ids.Add(id);
                return id;
            });
        }
        return ids;
    }

    public static IEnumerable<Guid> Enumerate(ImportProfile profile)
    {
        var ids = new HashSet<Guid>();
        RewriteSettings(profile.Settings, id =>
        {
            ids.Add(id);
            return id;
        });
        return ids;
    }

    public static string Rewrite(string source, Func<Guid, Guid> map) =>
        NanoVideo.Core.Assets.DataAssetDocument.Parse(source) is null ? source : Rewrite(source, map, false);

    internal static string RewriteSettings(string source, Func<Guid, Guid> map) => Rewrite(source, map, true);

    // Only AssetRef<T> objects and the explicit icon reference carry asset identity.
    private static string Rewrite(string source, Func<Guid, Guid> map, bool settings)
    {
        var root = JsonNode.Parse(source)!.AsObject();
        var changed = false;
        if (!settings && root["TypeId"]?.GetValue<string>() == RigMask.TYPE_ID)
        {
            Remap(root["Data"]?["RigId"]);
        }
        Visit(settings ? root : root["Data"]);
        if (!settings)
        {
            Remap(root["Icon"]);
        }
        return changed ? root.ToJsonString(new() { WriteIndented = true }) : source;

        void Remap(JsonNode? node)
        {
            if (node is JsonValue value && value.TryGetValue<string>(out var text) &&
                Guid.TryParse(text, out var id) && id != Guid.Empty && map(id) is var replacement && replacement != id)
            {
                value.ReplaceWith(replacement);
                changed = true;
            }
        }

        void Visit(JsonNode? item)
        {
            if (item is JsonObject obj)
            {
                if (obj.Count == 1 && obj.ContainsKey("Id"))
                {
                    Remap(obj["Id"]);
                }
                else
                {
                    foreach (var child in obj)
                    {
                        Visit(child.Value);
                    }
                }
            }
            else if (item is JsonArray list)
            {
                foreach (var child in list)
                {
                    Visit(child);
                }
            }
        }
    }
}
