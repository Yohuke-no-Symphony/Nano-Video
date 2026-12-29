using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Studio;

internal sealed record AssetReferenceBinding(AssetReferenceField Field, Func<Guid?, ProjectDocument> Write);
