using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

internal static class VariantIntegrity
{
    internal static bool Valid(TimelineDocument candidate, ProjectDocument document)
    {
        var sequence = candidate.Sequence;
        var local = ProjectReferences.LocalSources(sequence).Concat(ProjectReferences.Effects(sequence).Select(e => e.Id)).ToArray();
        var ids = local.ToHashSet();
        if (ids.Count != local.Length || ids.Contains(Guid.Empty) ||
            ProjectReferences.Drivers(sequence).Any(d => d.Source is { } source && !ids.Contains(source.ObjectId)))
        {
            return false;
        }
        try
        {
            foreach (var track in sequence.Tracks)
            {
                _ = sequence.Hierarchy(track).ToArray();
                for (var i = 0; i < track.Clips.Length; i++)
                {
                    var clip = track.Clips[i];
                    if (clip.Start < 0 || clip.Duration <= 0 || clip.Speed <= 0 ||
                        clip.Rig is { } rig && AssetCatalog.InvalidRigSources(sequence, rig).Any() ||
                        clip.QueueSourceId is { } queue && !clip.Effects
                            .Any(e => e.Material?.MaterialId == queue))
                    {
                        return false;
                    }
                    if (i > 0 && track.Clips[i - 1] is { } previous && previous.End > clip.Start + 1e-7 &&
                        !track.Transitions.Any(t => t.LeftId == previous.Id && t.RightId == clip.Id &&
                            Math.Abs(t.Duration - (previous.End - clip.Start)) < 1e-7))
                    {
                        return false;
                    }
                }
                foreach (var transition in track.Transitions)
                {
                    var index = Array.FindIndex(track.Clips, c => c.Id == transition.LeftId);
                    if (index < 0 || index + 1 >= track.Clips.Length || track.Clips[index + 1].Id != transition.RightId)
                    {
                        return false;
                    }
                }
            }
            CompositionGraph.Validate(CompositionVariants.Replace(document, candidate));
            return true;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }
}
