using NanoVideo.Core.Projects;

namespace NanoVideo.Pipeline;

internal sealed class MusicBinding(MusicController controller, MusicRequest[] requests, Clip[] clips)
{
    private readonly double[] latestEnd = Index(clips);

    internal MusicController Controller => controller;
    internal MusicRequest[] Requests => requests;
    internal Clip[] Clips => clips;
    internal Dictionary<Guid, MusicStream> Sources { get; } = [];

    internal IEnumerable<Guid> AssetIds => controller.TrackId.HasValue
        ? clips.Select(c => c.AssetId!.Value).Distinct()
        : [controller.AssetId ?? Guid.Empty];

    internal double? Sample(MusicRequest request, VideoTime time)
    {
        if (!controller.TrackId.HasValue)
        {
            var source = Sources.GetValueOrDefault(controller.AssetId ?? Guid.Empty);
            return source?.Sample(request, time);
        }
        // The incoming clip takes control during transition overlap. Leave gaps empty instead of reusing the previous sample.
        var left = 0;
        var right = clips.Length;
        while (left < right)
        {
            var mid = left + (right - left) / 2;
            if (clips[mid].Start <= time)
            {
                left = mid + 1;
            }
            else
            {
                right = mid;
            }
        }
        for (var i = left - 1; i >= 0 && latestEnd[i] > time; i--)
        {
            var clip = clips[i];
            if (time < clip.End)
            {
                var source = Sources.GetValueOrDefault(clip.AssetId!.Value);
                var value = source?.Sample(request, clip.SourceTime(time));
                return request.Output == MusicOutput.Bpm ? value * clip.Speed : value;
            }
        }
        return 0;
    }

    private static double[] Index(Clip[] clips)
    {
        var ends = new double[clips.Length];
        for (var i = 0; i < clips.Length; i++)
        {
            ends[i] = i == 0 ? clips[i].End : Math.Max(ends[i - 1], clips[i].End);
        }
        return ends;
    }
}
