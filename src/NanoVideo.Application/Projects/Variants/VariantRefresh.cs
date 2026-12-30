using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

/// <summary>Complete result of one inheritance check. Dependency issues block only affected branches. Returns the original project object when unchanged.</summary>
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
