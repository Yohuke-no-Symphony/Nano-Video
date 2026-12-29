using NanoVideo.Core.Projects;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    public ValueTask<TimelineSequence> BakeAsync(PropertyReference address, double ownerStart, double localStart,
        double localEnd, double samplesPerSecond, CancellationToken token, IProgress<double>? progress = null)
    {
        var snapshot = preview;
        var inputs = snapshot?.Properties ?? propertySet ?? PropertyInputs(file.Document);
        return DriverBake.ApplyAsync(inputs.Sequence, address, localStart, localEnd, samplesPerSecond,
            Sample, token);

        ValueTask<PropertyValue> Sample(double localTime, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            var time = ownerStart + localTime;
            var result = inputs.At(time).Evaluate(address).Value;
            progress?.Report((localTime - localStart) / (localEnd - localStart));
            return ValueTask.FromResult(result);
        }
    }
}
