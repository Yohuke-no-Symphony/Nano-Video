using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

/// <summary>一次继承检查的完整结果。依赖问题只阻止相关分支，未变化时返回原始工程对象。</summary>
public sealed record VariantRefresh(ProjectDocument Document, Guid[] Updated, CompositionUpdate[] Conflicts,
    VariantRefreshFailure[] Failures)
{
    public void ThrowIfFailed()
    {
        if (Failures.Length > 0)
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, Failures.Select(item => item.Message)));
        }
    }
}
