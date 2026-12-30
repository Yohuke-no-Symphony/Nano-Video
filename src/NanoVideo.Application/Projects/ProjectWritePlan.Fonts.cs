using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public sealed partial class ProjectWritePlan
{
    /// <summary>Publishes newly referenced bundled fonts without saving unrelated edits.</summary>
    public static ProjectDocument ImportFonts(ProjectFile file, ProjectDocument previous)
    {
        var fonts = RequiredFonts(file, previous);
        if (fonts.Length == 0)
        {
            return file.Document;
        }
        using var plan = new ProjectWritePlan(file, default);
        plan.GuardManifest();
        plan.Result = plan.CopyFonts(file, fonts);
        plan.SetManifestRevision();
        plan.PrepareJournal();
        return plan.Commit().Document;
    }

    internal ProjectFile StageFonts(ProjectFile file) => CopyFonts(file, RequiredFonts(file, null));

    private static ProjectResource[] RequiredFonts(ProjectFile file, ProjectDocument? previous)
    {
        var document = file.Document;
        var available = DefaultFonts.Resources.Where(font => document.Resources.All(r => r.Id != font.Id)).ToArray();
        if (available.Length == 0)
        {
            return [];
        }
        var needed = new HashSet<Guid>();
        if (document.Resources != previous?.Resources)
        {
            needed.UnionWith(ResourceReferences.StyleFonts(document));
        }
        if (!ReferenceEquals(document.Sequence, previous?.Sequence))
        {
            Collect(document.Sequence);
        }
        if (document.Timelines != previous?.Timelines)
        {
            var unchanged = previous is null ? null :
                ProjectReferences.Sequences(previous).ToHashSet(ReferenceEqualityComparer.Instance);
            foreach (var timeline in document.Timelines)
            {
                if (timeline.Id != document.TimelineId && unchanged?.Contains(timeline.Sequence) != true)
                {
                    Collect(timeline.Sequence);
                }
            }
        }
        return available.Where(font => needed.Contains(font.Id)).ToArray();

        void Collect(TimelineSequence sequence)
        {
            needed.UnionWith(ResourceReferences.TimelineResources(sequence));
            needed.UnionWith(ProjectReferences.Suspended(sequence).Select(item => item.Edit.FontAssetId).OfType<Guid>());
        }
    }

    internal static ProjectResource LocateFont(ProjectFile file, ProjectResource font)
    {
        var occupied = AssetDatabase.DescribeAssets(file.Document).Select(a => a.Path?.Normalize())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var path = AssetDisk.AvailablePath(file.DirectoryPath, "Assets", font.Name, reserve: name => !occupied.Contains(name.Normalize()));
        return font with { Path = path };
    }

    private ProjectFile CopyFonts(ProjectFile file, ProjectResource[] fonts)
    {
        foreach (var font in fonts)
        {
            var item = LocateFont(file, font);
            var path = AssetDisk.Resolve(root, item.Path);
            if (Exists(path) || Exists(path + ".meta"))
            {
                throw Changed(path);
            }
            var temp = StageName();
            AssetCopy.Create(DefaultFonts.PathFor(font.Id)!, temp, token);
            _ = Watch(path);
            Add(temp, path, null, false, media: true);
            AssetMetadata.Ensure(root, path, font.Id, "Resource", this);
            var resource = item with { Revision = AssetDisk.Stamp(temp) };
            file = file with { Document = file.Document with { Resources = [.. file.Document.Resources, resource] } };
        }
        return file;
    }
}
