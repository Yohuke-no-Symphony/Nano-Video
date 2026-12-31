using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

/// <summary>Maps an editable JSON container to independently addressable resources.</summary>
public static class SubAssetStorage
{
    private const string MEMBERS = "SubAssets";
    private const string PREFIX = "\"SubAssets\":";

    public static ProjectResource Attach(ProjectResource parent, ProjectResource child)
    {
        var member = new AssetMember(parent.Id, child.Name);
        var result = child with { SubAsset = member, Path = $"{parent.Path}/{member.Name}" };
        Validate(parent, result);
        return result;
    }

    internal static void Validate(ProjectResource parent, ProjectResource child)
    {
        if (parent.Extension is not (".nvrig" or ".nvcontroller") || parent.Origin is not null || parent.SubAsset is not null ||
            child.Origin is not null || child.Extension is not (".nvanim" or ".nvasset") ||
            child.Extension == ".nvanim" && parent.Extension != ".nvrig" ||
            child.SubAsset is not { } member || member.ParentId != parent.Id || child.Id == parent.Id ||
            child.Id == Guid.Empty || string.IsNullOrWhiteSpace(member.Name) || member.Name.Any(char.IsControl) ||
            member.Name.IndexOfAny(['/', '\\', ':', '\0']) >= 0 ||
            child.Path != $"{parent.Path}/{member.Name}" || !child.Missing && parent.Missing)
        {
            throw AssetMetadata.Invalid(child.Path);
        }
    }

    public static string Pack(ProjectResource parent, IEnumerable<ProjectResource> children)
    {
        var members = children.Where(r => !r.Missing).OrderBy(r => r.Id).ToArray();
        if (members.Length == 0)
        {
            return parent.Source;
        }
        using var root = JsonDocument.Parse(parent.Source);
        if (root.RootElement.ValueKind != JsonValueKind.Object || root.RootElement.TryGetProperty(MEMBERS, out _))
        {
            throw AssetMetadata.Invalid(parent.Path);
        }
        // Keep the editor's exact source for conflict checks and for round-trips through typed serializers.
        var buffer = new StringBuilder(PREFIX).Append('[');
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<Guid>();
        foreach (var child in members)
        {
            Validate(parent, child);
            if (!names.Add(child.Name.Normalize()) || !ids.Add(child.Id) ||
                AssetDatabase.EmbeddedId(child.Extension, child.Source) is { } id && id != child.Id)
            {
                throw AssetMetadata.Invalid(child.Path);
            }
            if (ids.Count > 1)
            {
                buffer.Append(',');
            }
            using var content = JsonDocument.Parse(child.Source);
            if (content.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw AssetMetadata.Invalid(child.Path);
            }
            buffer.Append("{\"Id\":\"").Append(child.Id).Append("\",\"Name\":").Append(JsonSerializer.Serialize(child.Name));
            if (child.ImportProfile is not null)
            {
                buffer.Append(",\"ImportProfile\":").Append(JsonSerializer.Serialize(child.ImportProfile));
            }
            buffer.Append(",\"Content\":").Append(content.RootElement.GetRawText()).Append('}');
        }
        buffer.Append("],");
        return parent.Source.Insert(parent.Source.IndexOf('{') + 1, buffer.ToString());
    }

    public static ProjectResource[] Unpack(ProjectResource resource)
    {
        if (resource.Extension is not (".nvrig" or ".nvcontroller") || !resource.Source.Contains(MEMBERS, StringComparison.Ordinal))
        {
            return [resource];
        }
        using var json = JsonDocument.Parse(resource.Source);
        var root = json.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(MEMBERS, out var members))
        {
            return [resource];
        }
        if (members.ValueKind != JsonValueKind.Array || root.EnumerateObject().Count(p => p.NameEquals(MEMBERS)) != 1)
        {
            throw AssetMetadata.Invalid(resource.Path);
        }
        var start = resource.Source.IndexOf('{') + 1;
        var prefix = PREFIX + members.GetRawText() + ",";
        string source;
        if (resource.Source.AsSpan(start).StartsWith(prefix, StringComparison.Ordinal))
        {
            source = resource.Source.Remove(start, prefix.Length);
        }
        else
        {
            // External editors may reorder or reformat properties.
            var body = JsonNode.Parse(resource.Source)!.AsObject();
            body.Remove(MEMBERS);
            source = body.ToJsonString();
        }
        var parent = resource with { Source = source };
        var result = new List<ProjectResource> { parent };
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<Guid>();
        foreach (var entry in members.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("Id", out var key) ||
                key.ValueKind != JsonValueKind.String || !key.TryGetGuid(out var id) || !ids.Add(id) ||
                !entry.TryGetProperty("Name", out var label) || label.ValueKind != JsonValueKind.String ||
                label.GetString() is not { } name || !names.Add(name.Normalize()) || Path.GetFileName(name) != name ||
                !entry.TryGetProperty("Content", out var content) || content.ValueKind != JsonValueKind.Object)
            {
                throw AssetMetadata.Invalid(resource.Path);
            }
            var text = content.GetRawText();
            var child = Attach(parent, new(id, name, text)
            {
                Revision = ScriptFiles.Hash(text),
                ImportProfile = entry.TryGetProperty("ImportProfile", out var profile) ? profile.Deserialize<ImportProfile>() : null
            });
            if (AssetDatabase.EmbeddedId(child.Extension, text) is { } embedded && embedded != id)
            {
                throw AssetMetadata.Invalid(child.Path);
            }
            result.Add(child);
        }
        return [.. result];
    }
}
