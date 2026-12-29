using NanoVideo.Application.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Pipeline;

internal sealed class OutputConflictException(CompositionUpdate[] conflicts)
    : InvalidOperationException(LanguageCatalog.Format("VersionConflict",
        string.Join(", ", conflicts.Select(update => update.Current.Name))))
{
    public Guid[] VariantIds { get; } = conflicts.Select(update => update.VariantId).ToArray();
}
