using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

/// <summary>A single inspector value available for reading and writing. The host rechecks its type, path and range against the declaration.</summary>
public sealed record InspectorValue(PropertyValue? Number = null, ComponentLiteral? Literal = null,
    Guid? Reference = null, float[]? Series = null);
