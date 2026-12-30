using System.Text.Json.Serialization;

namespace NanoVideo.Core.Scripting;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EditorAssetEdit(EditorAssetOperation Operation, Guid Id, string? Path = null, string? Text = null);
