using System.Text.Json;

namespace NanoVideo.Application.Projects;

public sealed partial class ProjectVersions
{
    // Review only compares source versions. Use the same manifest and content encoding as retention without storing canceled reviews.
    internal async Task<string> InspectSourceAsync(CancellationToken token)
    {
        var document = VersionScope.Capture(project, token: token).Document;
        var dependencies = new List<VersionDependency>();
        foreach (var item in VersionSource.Enumerate(document))
        {
            token.ThrowIfCancellationRequested();
            var path = item.Original(project.DirectoryPath, project.Document);
            string hash;
            long length;
            if (item.Content is not null)
            {
                var bytes = await item.BytesAsync(path, token).ConfigureAwait(false);
                hash = Digest(bytes);
                length = bytes.LongLength;
            }
            else
            {
                if (path is null || !File.Exists(path))
                {
                    throw VersionScope.Missing(item.Path);
                }
                (hash, length) = await InspectAsync(path, token).ConfigureAwait(false);
            }
            dependencies.Add(new(item.Id, item.Kind, item.Path, hash, length));
        }
        token.ThrowIfCancellationRequested();
        var manifest = new VersionManifest(document, document.Graph, [.. dependencies]);
        return Digest(JsonSerializer.SerializeToUtf8Bytes(manifest));
    }

    internal Task<ProjectVersion> AcceptUpdateAsync(CompositionUpdate update, CancellationToken token)
    {
        var document = VersionScope.Capture(project, token: token).Document;
        return SaveDesignAsync(CompositionVariants.BaseReference(update.VariantId), document, null, token, update);
    }

    private void ValidateUpdate(CompositionUpdate update, Dictionary<string, string> references, string sourceVersion)
    {
        var key = CompositionVariants.BaseReference(update.VariantId);
        if (sourceVersion != update.SourceVersion || references.GetValueOrDefault(key) != update.Input.RegisteredBase)
        {
            throw new VariantStaleException();
        }
        foreach (var version in update.Candidate.Variant!.Unmatched.Select(edit => edit.BaseVersion).Distinct())
        {
            _ = ReadManifest(version);
            references[CompositionVariants.UnmatchedReference(update.VariantId, version)] = version;
        }
    }
}
