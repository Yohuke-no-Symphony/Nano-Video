namespace NanoVideo.Core.Projects;

/// <summary>Booleans use true or false, enums use declared names and text stays verbatim. Preserve the original value on type changes.</summary>
public sealed record ComponentLiteral(string Type, string Value);
