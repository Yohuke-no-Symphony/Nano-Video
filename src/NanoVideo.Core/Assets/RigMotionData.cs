using System.Text.Json;
using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Assets;

/// <summary>Native motion files share the DataAsset payload and retain their editor-specific extensions.</summary>
public static class RigMotionData
{
    public static DataAssetDocument Read(string source, string typeId)
    {
        using var json = JsonDocument.Parse(source);
        var root = json.RootElement;
        if (root.ValueKind == JsonValueKind.Object)
        {
            if (root.TryGetProperty(nameof(DataAssetDocument.TypeId), out _))
            {
                var doc = root.Deserialize<DataAssetDocument>();
                if (doc?.TypeId == typeId && doc.Data.ValueKind == JsonValueKind.Object)
                {
                    return doc;
                }
            }
            else if (!root.TryGetProperty(nameof(DataAssetDocument.Data), out _) &&
                (typeId == RigAnimation.TYPE_ID && root.TryGetProperty(nameof(RigAnimation.Curves), out _) ||
                 typeId == RigAnimator.TYPE_ID && root.TryGetProperty(nameof(RigAnimator.Layers), out _)))
            {
                return new(typeId, root.Clone());
            }
        }
        throw new JsonException(typeId);
    }
}
