using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    private PropertyValue? MusicAt(DriverSignal signal) => lifetime.IsClosing ? null : music?.Sample(signal);

    private static bool CanReuseMusic(TimelineSequence loaded, TimelineSequence edited)
    {
        if (loaded == edited)
        {
            return true;
        }
        if (!loaded.Controllers.SequenceEqual(edited.Controllers))
        {
            return false;
        }
        if (loaded.Controllers.Length == 0)
        {
            return true;
        }

        // Only a change of source, requested signal or envelope requires new analysis.
        var ids = loaded.Controllers.Select(controller => controller.Id).ToHashSet();
        IEnumerable<(Guid, string, VideoTime, VideoTime)> Requests(TimelineSequence sequence) =>
            ProjectReferences.Drivers(sequence).Where(d => d.Enabled && d.Operation != DriverOperation.Clamp &&
                    d.ControllerId is { } id && ids.Contains(id))
                .Select(d => (d.ControllerId!.Value, d.Output, d.Mapping?.Attack ?? 0, d.Mapping?.Release ?? 0));
        if (Requests(edited).Except(Requests(loaded)).Any())
        {
            return false;
        }

        var tracks = loaded.Controllers.Select(c => c.TrackId).OfType<Guid>().ToHashSet();
        if (tracks.Count == 0)
        {
            return true;
        }
        IEnumerable<(Guid, Guid?, VideoTime, VideoTime, double, VideoTime)> Clips(TimelineSequence sequence) =>
            sequence.Tracks.Where(track => sequence.Hierarchy(track).Any(parent => tracks.Contains(parent.Id)))
                .SelectMany(track => track.Clips).Where(c => c.Kind is ClipKind.Audio or ClipKind.Video or ClipKind.Midi)
                .Select(c => (c.Id, c.AssetId, c.Start, c.Duration, c.Speed, c.SourceTime(c.Start)));
        return Clips(loaded).SequenceEqual(Clips(edited));
    }
}
