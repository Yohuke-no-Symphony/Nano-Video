using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public sealed partial class ProjectWritePlan
{
    internal ProjectFile UpgradePoses(ProjectFile file)
    {
        var updated = RigResources.UpgradePoses(file.Document, relative =>
        {
            var target = AssetDisk.Resolve(root, relative);
            return Exists(target) || Exists(target + ".meta");
        });
        if (ReferenceEquals(updated, file.Document))
        {
            return file;
        }
        var backup = Path.Combine(root, "backup", $"poses-{Guid.NewGuid():N}");
        foreach (var pose in file.Document.Resources.Where(r => r.Extension == ".nvpose" && !r.Missing && r.Origin is null))
        {
            var path = AssetDisk.Resolve(root, pose.Path);
            if (Watch(path) is null)
            {
                if (pose.Revision is not null && File.Exists(file.Path))
                {
                    throw Changed(path);
                }
                continue;
            }
            if (pose.Revision != ScriptFiles.Hash(File.ReadAllText(path, ScriptFiles.utf8)))
            {
                throw Changed(path);
            }
            _ = Watch(path + ".meta");
            AssetMetadata.Check(root, path, pose.Id, "Resource");
            var destination = Path.Combine(backup, pose.Path);
            Relocate(path, destination);
            if (File.Exists(path + ".meta"))
            {
                Relocate(path + ".meta", destination + ".meta");
            }
        }
        return file with { Document = updated };
    }
}
