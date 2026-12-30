using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

/// <summary>Stable snapshot for one source version check. Preview activates the candidate variant, while applying the update preserves the user's active timeline.</summary>
public sealed class CompositionUpdate
{
    internal CompositionUpdate(VariantInput input, TimelineDocument candidate, VariantChange[] changes,
        VariantConflict[] conflicts, IReadOnlyDictionary<string, VariantResolution> decisions,
        TimelineDocument? incoming = null)
    {
        Input = input;
        Incoming = incoming;
        Candidate = candidate;
        Changes = changes;
        Conflicts = conflicts;
        Decisions = decisions;
        AffectedTimelineIds = CompositionVariants.Affected(input.Document, Current.Id);
        Preview = TimelineFiles.Activate(CompositionVariants.Replace(input.Document, candidate), Current.Id);
    }

    internal VariantInput Input { get; }
    internal IReadOnlyDictionary<string, VariantResolution> Decisions { get; }
    public Guid VariantId => Current.Id;
    public Guid SourceId => Current.Variant!.SourceId;
    public string BaseVersion => Current.Variant!.BaseVersion;
    public string SourceVersion => Input.SourceVersion;
    public string? ValidVersion => Input.ValidVersion;
    public TimelineDocument Current => Input.Current;
    public TimelineDocument? Incoming { get; }
    public TimelineDocument Candidate { get; }
    public ProjectDocument Preview { get; }
    public VariantChange[] Changes { get; }
    public VariantConflict[] Conflicts { get; }
    public Guid[] AffectedTimelineIds { get; }
    public bool HasChanges => Changes.Length > 0 || Conflicts.Length > 0;
    public bool CanApply => Input.Captured && HasChanges && Conflicts.Length == 0;
}
