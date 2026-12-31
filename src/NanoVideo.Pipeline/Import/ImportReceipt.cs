using NanoVideo.Core.Projects;

namespace NanoVideo.Pipeline;

internal sealed record ImportReceipt(string Recipe, Dictionary<Guid, string> Dependencies, ProjectAsset[] Assets,
    ProjectResource[] Resources);
