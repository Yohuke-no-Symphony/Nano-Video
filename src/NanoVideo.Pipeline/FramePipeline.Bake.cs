using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    public async ValueTask<TimelineSequence> BakeAsync(PropertyReference address, VideoTime ownerStart, VideoTime localStart,
        VideoTime localEnd, double samplesPerSecond, CancellationToken token, IProgress<double>? progress = null)
    {
        using var lease = lifetime.Enter(token);
        var snapshot = preview;
        var inputs = snapshot?.Properties ?? propertySet ?? PropertyInputs(file.Document);
        // Sample the original driver stack, retaining baked data on every other input and outside the new range.
        var live = inputs.LiveInput(address);
        return await DriverBake.ApplyAsync((snapshot?.Authored ?? authored).Sequence, address, localStart, localEnd, samplesPerSecond,
            Sample, lease.Token).ConfigureAwait(false);

        async ValueTask<PropertyValue> Sample(double localTime, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            var time = ownerStart + localTime;
            var rate = file.Document.FrameRate;
            var seconds = time - file.Document.Range.Start;
            var index = (long)Math.Floor(Math.BitIncrement(seconds * rate.Numerator / rate.Denominator));
            var context = file.Document.Range.Map(new FrameContext(index, rate) { AnimationSeconds = seconds }, SourceDuration);
            var frame = Describe(context, snapshot?.Engine ?? engine);
            var properties = await EvaluatePropertiesAsync(live, frame, cancellation).ConfigureAwait(false);
            var result = properties.Evaluate(address).Value;
            progress?.Report((localTime - localStart) / (localEnd - localStart));
            return result;
        }
    }
}
