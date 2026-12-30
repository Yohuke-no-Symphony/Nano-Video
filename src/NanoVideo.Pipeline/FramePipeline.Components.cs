using NanoVideo.Application.Projects;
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

    private FrameContext Describe(FrameContext frame, TimelineEngine current) => frame with
    {
        CanvasWidth = Size.Width,
        CanvasHeight = Size.Height,
        Chapter = current.ChapterAt(frame.SourceSeconds) is { } chapter
            ? new(chapter.Index, chapter.Marker.Name, chapter.Elapsed, chapter.Duration) : new(-1, "", 0, 0)
    };

    private void BindComponents(ProjectScripts compiled, bool trusted)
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
            foreach (var port in schema.Inputs.Where(port => port.ObjectKind != ComponentObjectKind.Any))
            {
                if (component.Objects.TryGetValue(port.Id, out var id) && !ComponentObjects.Accepts(port.ObjectKind, file.Document, id))
                {
                    throw new InvalidDataException(LanguageCatalog.Format("ScriptObjectTypeMismatch", port.Name));
                }
            }
            if (componentWorker is null)
            {
                componentWorker = new();
                componentWorker.SetProject(compiled);
            }
        }
    }

    private async ValueTask<PropertyFrame> EvaluatePropertiesAsync(FramePropertySet inputs, FrameContext frame,
        CancellationToken token, bool publish = true, double? eventWindow = null)
    {
        if (componentSchemas is null)
        {
            return inputs.At(frame.SourceSeconds, context: frame, token: token, eventWindow: eventWindow);
        }
        var values = new ComponentFrame(frame.SourceSeconds, frame.FrameIndex);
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
        return publish ? inputs.Publish(values, frame, token) : inputs.Read(values, frame, token, eventWindow);

        async ValueTask Evaluate(ScriptComponent component, Guid owner, Clip? clip)
        {
            var time = frame.SourceSeconds;
            var local = time - (clip?.Start ?? 0) - component.EffectStart;
            if (!component.Enabled || clip is not null && (local < 0 || time >= clip.End) ||
                component.EffectDuration is { } length && local >= length)
            {
                values.Skip(component.Id);
                return;
            }
            token.ThrowIfCancellationRequested();
            var schema = componentSchemas[component.ScriptId];
            var context = frame with
            {
                ClipSeconds = local + (clip?.LocalOffset ?? 0),
                ClipSourceSeconds = clip?.SourceTime(time) ?? time
            };
            var data = ResolveInputs(schema, component, owner, time, local, inputs);
            var reportedFailure = false;
            void Log(ScriptLog log)
            {
                reportedFailure |= log.Level == "Error";
                ScriptLogged?.Invoke(log with
                {
                    ScriptId = log.ScriptId ?? component.ScriptId, ComponentId = component.Id, ObjectId = owner,
                    TimelineId = file.Document.TimelineId, FrameIndex = context.FrameIndex
                });
            }

            renderRequest.Value?.BeginScript();
            ScriptResult result;
            try
            {
                var simulation = schema.IsStateful ? ScriptSimulation(schema, component, owner, clip, inputs) : null;
                result = await componentWorker!.ExecuteComponentAsync(component.ScriptId, context, data,
                    TimeSpan.FromSeconds(10), true, token, Log, simulation).ConfigureAwait(false);
            }
            finally
            {
                renderRequest.Value?.EndScript();
            }
            token.ThrowIfCancellationRequested();
            values.Record(data, result);
            if (!result.Success)
            {
                if (publish)
                {
                    inputs.RecordFailure(values);
                }
                foreach (var error in result.Diagnostics.Where(d => d.IsError && (!reportedFailure || d.Id != "VM1000")))
                {
                    Log(new("Error", error.Message, error.FilePath ?? schema.Path, error.Line, error.Column, "", error.ScriptId ?? component.ScriptId)
                    {
                        Compilation = result.Compilation, WorkerProcessId = result.WorkerProcessId
                    });
                }
                throw new InvalidDataException(string.Join(" · ", result.Diagnostics.Select(error =>
                    $"{schema.MenuPath} ({error.Line},{error.Column}) {error.Message}")));
            }
        }
    }

    private ComponentInputs ResolveInputs(ComponentSchema schema, ScriptComponent component, Guid owner, double time,
        double local, FramePropertySet inputs)
    {
        Dictionary<string, PropertyValue> parameters = [];
        Dictionary<string, double> musicInputs = [];
        PropertyFrame? published = null;
        foreach (var port in schema.Inputs)
        {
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
                value = curve.IsVector ? new(curve.EvaluateVector(local)) : new(curve.Evaluate(local));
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
            InstancePath = instancePath.Value,
            Parameters = parameters, Objects = component.Objects, Series = component.Series, Music = musicInputs
        };
    }
}
