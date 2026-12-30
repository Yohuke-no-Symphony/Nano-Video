namespace NanoVideo.Application.Projects;

public static partial class CompositionVariants
{
    /// <summary>Updates the source and downstream variants in order. Apply the returned project as one edit. Conflicts and failures preserve the local design.</summary>
    public static Task<VariantRefresh> RefreshAsync(ProjectFile file, CancellationToken token = default) =>
        new VariantRefreshSession(file, true, token).RunAsync();

    /// <summary>Updates variants needed by this output in memory for inspection and export. The result cannot replace an accepted baseline.</summary>
    public static Task<VariantRefresh> RefreshOutputAsync(ProjectFile file, CancellationToken token = default) =>
        new VariantRefreshSession(file, false, token).RunAsync();
}
