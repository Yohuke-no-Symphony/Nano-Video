using System.Collections.Concurrent;
using System.Collections.Immutable;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Localization;
using NanoVideo.Scripting;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    private ScriptWorkerClient? componentWorker;
    private IReadOnlyDictionary<Guid, ComponentSchema>? componentSchemas;
    private ConcurrentDictionary<(string? Path, Guid Component, Guid Target), byte>? ignoredAnimatorTargets;
    internal long ComponentRequestCount => componentWorker?.ComponentRequestCount ?? 0;
    internal long ComponentWorkerStarts => componentWorker?.WorkerStartCount ?? 0;
    internal int? ComponentWorkerProcessId => componentWorker?.WorkerProcessId;

    private FrameContext Describe(FrameContext frame, TimelineEngine current) => frame with
    {
        Blackboard = current.Blackboard,
        CanvasWidth = Size.Width,
        CanvasHeight = Size.Height,
        Chapter = current.ChapterAt(frame.SourceSeconds) is { } chapter
            ? new(chapter.Index, chapter.Marker.Name, chapter.Elapsed, chapter.Duration) : new(-1, "", 0, 0)
    };

    private void BindComponents(ProjectScripts compiled, bool trusted, Lazy<AssetReader> scriptAssets)
    {
        var sequence = file.Document.Sequence;
        var used = sequence.Controllers.Select(c => c.Id).ToHashSet();
        if (compiled.Components.Count > 0)
        {
            var rules = new ScriptComponentRules(compiled.Components.Values);
            foreach (var track in sequence.Tracks)
            {
                rules.Validate(track);
                foreach (var clip in track.Clips.Where(clip => clip.Components.Length > 0))
                {
                    rules.Validate(clip);
                }
            }
        }
        foreach (var component in ProjectReferences.Components(sequence))
        {
            if (component.Id == Guid.Empty || !used.Add(component.Id))
            {
                throw new InvalidDataException(LanguageCatalog.Format("DriverInvalid", component.Id));
            }
            componentSchemas = compiled.Components;
            if (!component.Enabled)
            {
                continue;
            }
            if (!trusted)
            {
                throw new InvalidOperationException(LanguageCatalog.Get("PipelineScriptTrust"));
            }
            if (!compiled.Components.TryGetValue(component.ScriptId, out var schema))
            {
                throw new InvalidDataException(LanguageCatalog.Get("ScriptComponentMissing"));
            }
            foreach (var port in schema.ExpandInputs(component).Where(port => port.ObjectKind != ComponentObjectKind.Any))
            {
                if (!component.Objects.TryGetValue(port.Id, out var id))
                {
                    continue;
                }
                if (ComponentObjects.SourceKind(port.ObjectKind) is { } kind)
                {
                    if (ComponentObjects.Accepts(port.ObjectKind, file.Document, id))
                    {
                        componentSources.Add((id, kind));
                    }
                    continue;
                }
                if (port.ObjectKind is not (ComponentObjectKind.TextClip or ComponentObjectKind.TextTrack or ComponentObjectKind.TextTiming)
                    && !ComponentObjects.Accepts(port.ObjectKind, file.Document, id))
                {
                    throw new InvalidDataException(LanguageCatalog.Format("ScriptObjectTypeMismatch", port.Name));
                }
            }
            if (componentWorker is null)
            {
                componentWorker = new(scriptAssets.Value);
                componentWorker.SetProject(compiled);
            }
        }
    }

    private async ValueTask<PropertyFrame> EvaluatePropertiesAsync(FramePropertySet inputs, FrameContext frame,
        CancellationToken token, bool publish = true, double? eventWindow = null, Action<ComponentFrame>? capture = null,
        Clip? replayTarget = null)
    {
        if (componentSchemas is null)
        {
            return inputs.At(frame.SourceSeconds, context: frame, token: token, eventWindow: eventWindow);
        }
        var recording = previewRecording.Value;
        var publishResult = publish && recording is not { IsWarmup: true };
        var values = new ComponentFrame(frame.SourceSeconds, frame.FrameIndex, frame.FrameRate);
        var pending = new List<ComponentCall>();
        Guid? reportedFailure = null;
        foreach (var track in inputs.Sequence.Tracks)
        {
            foreach (var component in track.Components)
            {
                await Evaluate(component, track.Id, null).ConfigureAwait(false);
            }
            foreach (var clip in track.Clips)
            {
                foreach (var component in clip.Components)
                {
                    await Evaluate(component, clip.Id, clip).ConfigureAwait(false);
                }
            }
        }
        await Flush().ConfigureAwait(false);
        capture?.Invoke(values);
        if (publish && recording is { IsWarmup: true })
        {
            // Particle simulation needs components already evaluated for this step. Reuse their results without rerunning scripts or using the inspector's display frame cache.
            recording.WarmupComponents = values;
        }
        return publishResult ? inputs.Publish(values, frame, token, recording is not null)
            : inputs.Read(values, frame, token, eventWindow);

        async ValueTask Evaluate(ScriptComponent component, Guid owner, Clip? clip)
        {
            var time = frame.SourceSeconds;
            var local = time - (clip?.Start ?? 0) - component.EffectStart;
            // A cut retains the original source history. Allow only the bound component's trimmed prefix during replay.
            var preroll = replayTarget is not null && clip is not null &&
                (owner == replayTarget.Id || component.Objects.Values.Contains(replayTarget.Id) ||
                    replayTarget.Rig!.Parameters.Any(p => p.Source == RigParameterSource.Component && p.SourceId == component.Id))
                ? clip.LocalOffset : 0;
            if (!component.Enabled || clip is not null && (local < -preroll || time >= clip.End) ||
                component.EffectDuration is { } length && local >= length)
            {
                await Flush().ConfigureAwait(false);
                values.Skip(component.Id);
                return;
            }
            token.ThrowIfCancellationRequested();
            var schema = componentSchemas[component.ScriptId];
            // Resolve independent manual parameters ahead of time. Read external bindings and step simulation inputs in their original order.
            var independent = !schema.IsStateful && schema.RequiredTypes.Length == 0 &&
                component is { MissingDependency: false, Fields: null, Objects.Count: 0, Music.Count: 0,
                    Series.Count: 0, Curves.Length: 0, PublishedInputs: null };
            if (!independent)
            {
                await Flush().ConfigureAwait(false);
            }
            var context = frame with
            {
                ClipSeconds = local + (clip?.LocalOffset ?? 0),
                ClipSourceSeconds = clip?.SourceTime(time) ?? time,
                Text = TextTimingSnapshot.At(clip, time - (clip?.Start ?? 0))
            };
            ComponentInputs data;
            try
            {
                data = ResolveInputs(schema, component, owner, time, local, inputs);
            }
            catch (InvalidDataException) when (pending.Count != 0)
            {
                // Run the valid prefix even if a later component has invalid inputs. Report errors from the prefix first.
                await Flush().ConfigureAwait(false);
                throw;
            }
            pending.Add(new(component.ScriptId, context, data));
            if (!independent)
            {
                var simulation = schema.IsStateful ? ScriptSimulation(schema, component, owner, clip, inputs, frame.FrameRate) : null;
                await Flush(simulation).ConfigureAwait(false);
            }
        }

        async ValueTask Flush(ComponentSimulation? simulation = null)
        {
            if (pending.Count == 0)
            {
                return;
            }
            token.ThrowIfCancellationRequested();
            var timeout = TimeSpan.FromSeconds(10);
            renderRequest.Value?.BeginScript();
            try
            {
                if (pending.Count == 1)
                {
                    var item = pending[0];
                    var result = await componentWorker!.ExecuteComponentAsync(item.ScriptId, item.Frame, item.Inputs,
                        timeout, true, token, Log, simulation).ConfigureAwait(false);
                    Record(item, result);
                }
                else
                {
                    var results = await componentWorker!.ExecuteComponentsAsync(pending, timeout, true, token, Log)
                        .ConfigureAwait(false);
                    for (var index = 0; index < results.Count; index++)
                    {
                        Record(pending[index], results[index]);
                    }
                }
                pending.Clear();
            }
            finally
            {
                renderRequest.Value?.EndScript();
            }
        }

        void Log(ScriptLog log)
        {
            if (log.Level == "Error")
            {
                reportedFailure = log.ComponentId;
            }
            ScriptLogged?.Invoke(log with { TimelineId = file.Document.TimelineId, FrameIndex = frame.FrameIndex });
        }

        void Record(ComponentCall item, ScriptResult result)
        {
            token.ThrowIfCancellationRequested();
            if (result.Success && result.MaterialWrites is { Length: > 0 } changes &&
                ValidateMaterialWrites(item.Inputs, changes) is { } message)
            {
                result = result with
                {
                    Diagnostics = [.. result.Diagnostics, new("VM2018", message, 0, 0, true)
                    {
                        ScriptId = item.ScriptId, ComponentId = item.Inputs.InstanceId, ObjectId = item.Inputs.ObjectId,
                        FilePath = componentSchemas[item.ScriptId].Path
                    }]
                };
            }
            if (publishResult && result.Success)
            {
                CollectPings(result);
            }
            values.Record(item.Inputs, result);
            if (result.AnimatorWrites is { Length: > 0 } writes && ScriptLogged is not null && result.Success)
            {
                foreach (var write in writes)
                {
                    // The mixer validates parameter names, types and values when the target samples its history.
                    if (rigs.TryGetValue(write.TargetId, out var rig) && rig.Animator is { Parameters.Length: > 0 })
                    {
                        continue;
                    }
                    var key = (item.Inputs.InstancePath, item.Inputs.InstanceId, write.TargetId);
                    if (!LazyInitializer.EnsureInitialized(ref ignoredAnimatorTargets).TryAdd(key, 0))
                    {
                        continue;
                    }
                    var warning = IgnoredAnimatorWrite(inputs.Sequence, write);
                    Log(new("Warning", warning, componentSchemas[item.ScriptId].Path, 0, 0, "", item.ScriptId,
                        ComponentId: item.Inputs.InstanceId, ObjectId: item.Inputs.ObjectId)
                    {
                        Compilation = result.Compilation, WorkerProcessId = result.WorkerProcessId
                    });
                }
            }
            if (!result.Success)
            {
                if (publishResult)
                {
                    inputs.RecordEvaluation(values, recording is not null);
                }
                var schema = componentSchemas[item.ScriptId];
                var reported = reportedFailure == item.Inputs.InstanceId;
                foreach (var error in result.Diagnostics.Where(d => d.IsError && (!reported || d.Id != "VM1000")))
                {
                    Log(new("Error", error.Message, error.FilePath ?? schema.Path, error.Line, error.Column, "",
                        error.ScriptId ?? item.ScriptId, ComponentId: item.Inputs.InstanceId, ObjectId: item.Inputs.ObjectId)
                    {
                        Compilation = result.Compilation, WorkerProcessId = result.WorkerProcessId
                    });
                }
                throw new InvalidDataException(string.Join(" · ", result.Diagnostics.Select(error =>
                    $"{schema.MenuPath} ({error.Line},{error.Column}) {error.Message}")));
            }
        }
    }

    private static string IgnoredAnimatorWrite(TimelineSequence sequence, RigParameterWrite write)
    {
        var name = sequence.Tracks.FirstOrDefault(track => track.Id == write.TargetId)?.Name ??
            sequence.Tracks.SelectMany(track => track.Clips).FirstOrDefault(clip => clip.Id == write.TargetId)?.Name;
        var target = name is null ? write.TargetId.ToString() : $"{name} ({write.TargetId})";
        return LanguageCatalog.Format("Rig.AnimatorWriteIgnored", write.Name ?? write.ParameterId.ToString(), target);
    }

    private ComponentInputs ResolveInputs(ComponentSchema schema, ScriptComponent component, Guid owner, VideoTime time,
        VideoTime local, FramePropertySet inputs)
    {
        Dictionary<string, PropertyValue> parameters = [];
        Dictionary<string, double> musicInputs = [];
        ImmutableDictionary<string, ImmutableArray<TextTimingSnapshot>>.Builder? texts = null;
        ImmutableDictionary<string, MediaSourceSnapshot>.Builder? media = null;
        PropertyFrame? published = null;
        foreach (var port in schema.ExpandInputs(component))
        {
            if (port.ObjectKind is ComponentObjectKind.TextTrack or ComponentObjectKind.TextClip or ComponentObjectKind.TextTiming)
            {
                if (component.Objects.TryGetValue(port.Id, out var id))
                {
                    bool? track = port.ObjectKind == ComponentObjectKind.TextTiming
                        ? null : port.ObjectKind == ComponentObjectKind.TextTrack;
                    var snapshots = TextSources(inputs.Sequence, id, time, track, out var valid);
                    if (!valid)
                    {
                        SourceWarning(component.Id, port.Id, id, port.Name, component.ScriptId, owner);
                    }
                    texts ??= ImmutableDictionary.CreateBuilder<string, ImmutableArray<TextTimingSnapshot>>();
                    texts[port.Id] = snapshots;
                }
                continue;
            }
            if (ComponentObjects.SourceKind(port.ObjectKind) is { } kind)
            {
                if (component.Objects.TryGetValue(port.Id, out var id))
                {
                    var snapshot = ComponentSource(inputs.Sequence, id, kind, time, out var valid);
                    if (!valid)
                    {
                        SourceWarning(component.Id, port.Id, id, port.Name, component.ScriptId, owner, "MediaSourceUnavailable");
                    }
                    if (snapshot is not null)
                    {
                        media ??= ImmutableDictionary.CreateBuilder<string, MediaSourceSnapshot>();
                        media[port.Id] = snapshot;
                    }
                }
                continue;
            }
            if (port.ComponentDefault is not { } initial)
            {
                continue;
            }
            var value = component.Parameters.GetValueOrDefault(port.Id, initial);
            if (component.PublishedInputs?.TryGetValue(port.Id, out var reference) == true)
            {
                published ??= inputs.At(time);
                value = published.Read(reference.ObjectId, reference.Property);
            }
            if (component.Curves.FirstOrDefault(c => c.Property == port.Id && c.Keys.Length > 0) is { } curve)
            {
                value = curve.EvaluateValue(local);
            }
            if (component.Music.GetValueOrDefault(port.Id) is { Enabled: true } driver)
            {
                var signal = MusicAt(new(new(component.Id, port.Id), driver, time, local))
                    ?? throw new InvalidDataException(LanguageCatalog.Format("DriverMissing", $"{schema.MenuPath} · {port.Name}"));
                value = PropertyBindings.MapInput(driver, signal);
                musicInputs[port.Id] = signal.Scalar;
            }
            if (!value.IsValid || value.Count != initial.Count)
            {
                throw new InvalidDataException(LanguageCatalog.Format("DriverInvalid", $"{schema.MenuPath} · {port.Name}"));
            }
            parameters[port.Id] = value;
        }
        return new(component.Id, owner)
        {
            Materials = inputs.Materials(owner),
            InstancePath = instancePath.Value,
            Parameters = parameters, Objects = component.Objects, Series = component.Series, Music = musicInputs,
            Fields = component.Fields, TextSources = texts?.ToImmutable(), MediaSources = media?.ToImmutable()
        };
    }
}
