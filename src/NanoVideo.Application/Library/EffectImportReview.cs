using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;

namespace NanoVideo.Application.Library;

public sealed class EffectImportReview
{
    internal EffectImportReview(EffectPackage package, ProjectFile target, GraphAsset? existing,
        IReadOnlyDictionary<Guid, Guid> reusable, string[] classConflicts, string[] nameConflicts, string[] changedInputs,
        bool compatible)
    {
        Package = package;
        Target = target;
        Existing = existing;
        Reusable = reusable;
        ClassConflicts = classConflicts;
        NameConflicts = nameConflicts;
        ChangedInputs = changedInputs;
        CanUpdate = existing != null && compatible;
    }

    public ProjectFile Target { get; }
    public EffectPackage Package { get; }
    public GraphAsset? Existing { get; }
    public IReadOnlyDictionary<Guid, Guid> Reusable { get; }
    public string[] ClassConflicts { get; }
    public string[] NameConflicts { get; }
    public string[] ChangedInputs { get; }
    public bool CanUpdate { get; }

    public ProjectWritePlan Prepare(bool reuseIdentical, bool update, CancellationToken token = default) =>
        Package.Prepare(this, reuseIdentical, update, token);
}
