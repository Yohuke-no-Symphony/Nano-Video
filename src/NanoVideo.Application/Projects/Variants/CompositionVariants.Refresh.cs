namespace NanoVideo.Application.Projects;

public static partial class CompositionVariants
{
    /// <summary>依次更新源和下游变体。将返回的工程作为一次编辑应用，冲突和失败保留原来的本地设计。</summary>
    public static Task<VariantRefresh> RefreshAsync(ProjectFile file, CancellationToken token = default) =>
        new VariantRefreshSession(file, true, token).RunAsync();

    /// <summary>只在内存中更新当前输出所需的变体。结果用于检查和导出，不能替代正式接受的新基线。</summary>
    public static Task<VariantRefresh> RefreshOutputAsync(ProjectFile file, CancellationToken token = default) =>
        new VariantRefreshSession(file, false, token).RunAsync();
}
