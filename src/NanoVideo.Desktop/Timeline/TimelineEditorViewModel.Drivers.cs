using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TimelineEditorViewModel
{
    private FramePropertySet? propertyDefaults;
    private TimelineSequence? boundSequence;
    private ProjectDocument? boundDocument;
    private FramePipeline? boundPipeline;
    private PropertyFrame? evaluatedFrame;
    private bool hasDrivers;

    public event Action? ResultsChanged;

    public void FrameReady(FramePipeline renderer)
    {
        if (renderer != Pipeline || !renderer.HasPropertyResults)
        {
            return;
        }
        evaluatedFrame = null;
        propertyDefaults = null;
        ResultsChanged?.Invoke();
    }

    public PropertyFrame? Properties(bool force = false)
    {
        var sequence = FieldPreview ?? Sequence;
        if (boundSequence != sequence || boundDocument != Document || boundPipeline != Pipeline)
        {
            boundPipeline = Pipeline;
            boundDocument = Document;
            boundSequence = sequence;
            evaluatedFrame = null;
            propertyDefaults = null;
            hasDrivers = PropertyBindings.HasDrivers(sequence);
        }
        if (!hasDrivers && !force)
        {
            return null;
        }
        if (propertyDefaults is null)
        {
            var context = sequence == Sequence ? Document : Document with { Sequence = sequence };
            propertyDefaults = Pipeline?.PropertyInputs(context) ?? new(context);
        }
        var rate = Document.FrameRate;
        var cadence = PreviewCadence.Create(rate, playback.Playing ? playback.PreviewFrameRate : 0, Origin, playback.Range.Duration);
        var index = cadence.SourceFrame(cadence.SlotAt(playback.Position));
        var time = Origin + index * (double)rate.Denominator / rate.Numerator;
        if (evaluatedFrame?.Time != time)
        {
            evaluatedFrame = propertyDefaults.At(time);
        }
        return evaluatedFrame;
    }

    public PropertyValue? ComponentValue(Guid id, string port, bool input = false)
    {
        var ready = CurrentComponentFrame(id);
        return ready?.Error is not null ? null : input ? ready?.Input(id, port) : ready?.Read(id, port);
    }

    internal ComponentFrame? CurrentComponentFrame(Guid id)
    {
        var frame = Properties(true);
        if (frame is not null && propertyDefaults?.EvaluationAt(frame.Time) is { } ready && ready.Inputs(id) is not null)
        {
            return ready;
        }
        return null;
    }

    public PropertyResult Result(TimelineRow row, out string? error, PropertyValue? materialValue = null)
    {
        var key = row.Property!;
        var frame = Properties(true)!;
        var fallback = materialValue ?? VectorChannel(row) ?? new PropertyValue(ChannelValue(row));
        frame.TryEvaluate(new(row.Effect?.Id ?? row.HostId, key), out var value, out error, fallback);
        return value;
    }

    public IReadOnlyDictionary<PropertyReference, PropertyValue> PropertyDefaults()
    {
        Properties(true);
        return propertyDefaults!.Defaults;
    }

    public void SetDrivers(TimelineRow row, PropertyDriver[] drivers)
    {
        var track = Sequence.Tracks.FirstOrDefault(t => t.Id == row.Track.Id);
        if (track is null || TimelineProperties.IsLocked(Sequence, track) || row.Locked)
        {
            throw new InvalidOperationException(UiLanguage.Get("SequenceTrackLocked"));
        }
        var address = new PropertyReference(row.Effect?.Id ?? row.HostId, row.Property!);
        var updated = PropertyBindings.Set(Sequence, address, drivers);
        Commit(_ => updated);
    }

    private PropertyValue HandValue(Track track, Clip? clip, string key, PropertyValue desired)
    {
        if (!(clip?.Drivers ?? track.Drivers).ContainsKey(key) || Properties() is not { } frame)
        {
            return desired;
        }
        return frame.TryEvaluate(new(clip?.Id ?? track.Id, key), out var result, out _)
            ? result.ManualFor(desired) : desired;
    }
}
