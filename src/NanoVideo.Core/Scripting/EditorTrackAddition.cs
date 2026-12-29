using System.Text.Json.Serialization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Scripting;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EditorTrackAddition(Guid Id, string Name, TrackKind Kind = TrackKind.Standard, Guid? ParentId = null);
