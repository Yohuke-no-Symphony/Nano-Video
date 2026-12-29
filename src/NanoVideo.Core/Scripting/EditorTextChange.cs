using System.Text.Json.Serialization;

namespace NanoVideo.Core.Scripting;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EditorTextChange(Guid ClipId, string Text);
