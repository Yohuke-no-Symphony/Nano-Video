using System.Text.RegularExpressions;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Media;

namespace NanoVideo.Pipeline;

internal static class MediaArtifacts
{
    private static readonly Regex imports = new(
        @"^([0-9a-f]{64})-[0-9a-f]{64}\.(?:(?:[0-9]+x[0-9]+\.)?(?:bgra|webp)|thumb|score|poster|proxy)\z");
    private static readonly Regex audio = new(
        @"^(?:mono|stereo)-48000-v3-([0-9a-f]{64})\.[0-9]+\.f32(?:\.digest)?\z");

    internal static bool Valid(string directory, Dictionary<string, string> artifacts)
    {
        foreach (var (name, stamp) in artifacts)
        {
            var path = Location(directory, name);
            if (!File.Exists(path) || stamp != AssetDisk.Stamp(path!))
            {
                return false;
            }
        }
        return true;
    }

    internal static void Collect(string directory, Dictionary<Guid, AssetImportRecord> records, HashSet<Guid> dirty,
        Dictionary<Guid, ProjectAsset> media)
    {
        var changed = dirty.Where(id => media.ContainsKey(id) && records[id].SourceHash is not null)
            .Select(id => records[id]).ToArray();
        if (changed.Length == 0)
        {
            return;
        }
        Capture(ProjectCache.IMPORTS, imports, changed.ToLookup(r => r.SourceHash!));
        Capture(ProjectCache.AUDIO, audio, changed.ToLookup(r => AudioImport.Identity(r.SourceHash!, media[r.Asset.Id].ImportSettings)));

        void Capture(string folder, Regex pattern, ILookup<string, AssetImportRecord> owners)
        {
            var root = ProjectCache.Resolve(directory, folder);
            if (!Directory.Exists(root))
            {
                return;
            }
            foreach (var path in Directory.EnumerateFiles(root))
            {
                var name = Path.GetFileName(path);
                var match = pattern.Match(name);
                if (match.Success && owners.Contains(match.Groups[1].Value) && new FileInfo(path).LinkTarget is null)
                {
                    foreach (var record in owners[match.Groups[1].Value])
                    {
                        record.Artifacts[name] = AssetDisk.Stamp(path);
                    }
                }
            }
        }
    }

    internal static void Prune(string directory, AssetImportRecord old, HashSet<string> active)
    {
        foreach (var (name, stamp) in old.Artifacts)
        {
            if (!active.Contains(name) && Location(directory, name) is { } path && File.Exists(path) &&
                AssetDisk.Stamp(path) == stamp)
            {
                File.Delete(path);
            }
        }
    }

    private static string? Location(string directory, string name) =>
        imports.IsMatch(name) ? ProjectCache.Resolve(directory, ProjectCache.IMPORTS, name) :
        audio.IsMatch(name) ? ProjectCache.Resolve(directory, ProjectCache.AUDIO, name) : null;
}
