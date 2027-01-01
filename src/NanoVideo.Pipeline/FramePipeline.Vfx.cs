using System.Diagnostics;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Vfx;
using NanoVideo.Graph;
using NanoVideo.Localization;
using NanoVideo.Rendering;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    private readonly Dictionary<Guid, VfxProgram> vfxPrograms = [];
    private readonly Dictionary<(Guid Id, string? Path), VfxPlayback> vfxInstances = [];
    private readonly Dictionary<Guid, VfxMask> vfxMasks = [];
    private readonly SemaphoreSlim vfxGate = new(1, 1);
    private VfxBatchRenderer? vfxBatch;
    private bool useSkiaParticles;

    private VfxProgram CompileVfx(ProjectDocument document, Guid id)
    {
        var asset = modules.Resolve(document, id)
            ?? throw new InvalidDataException(LanguageCatalog.Format("PipelineMissingEffect", id));
        return VfxGraphs.Compile(asset, document.Graphs);
    }

    private void LoadVfx()
    {
        var document = file.Document;
        foreach (var effect in ProjectReferences.Effects(document.Sequence).Where(e =>
                     e.Enabled && !e.MissingDependency && e.UsesGraph && e.Role == EffectRole.VisualEffect))
        {
            if (!vfxPrograms.ContainsKey(effect.GraphId))
            {
                vfxPrograms.Add(effect.GraphId, CompileVfx(document, effect.GraphId));
            }
        }
    }

    private async ValueTask<Action<SKCanvas>> RunVfxAsync(EffectInstance effect, FrameContext frame,
        TimelineSample sample, double local, Action<SKCanvas> first, CancellationToken token)
    {
        if (!effect.UsesGraph)
        {
            return first;
        }
        var revision = evaluating.Value;
        var document = revision?.Authored ?? file.Document;
        var elapsed = local - effect.Start;
        var start = frame.SourceSeconds - elapsed;
        VideoTime offset = document.Range.RestartAnimation
            ? Math.Max(-effect.SimulationOffset, document.Range.Start - start) : -effect.SimulationOffset;
        var origin = start + offset;
        var key = (effect.Id, instancePath.Value);
        var request = renderRequest.Value;
        var target = Math.Max(0, elapsed - offset);
        VfxFrame result;
        // A superseded root seek can stop at a complete particle tick. Feedback replay owns its
        // cancellation boundary, and component workers must finish their active calls.
        using var superseded = shaderFrame.Value is null &&
            previewRecording.Value is { Work: not null, Seek: { } seek } && seek.Token.CanBeCanceled
                ? CancellationTokenSource.CreateLinkedTokenSource(token, seek.Token) : null;
        var simulationToken = superseded?.Token ?? token;
        await vfxGate.WaitAsync(simulationToken).ConfigureAwait(false);
        try
        {
            // Precompositions can share a pipeline. Keep history and edit snapshots separate for each instance path.
            if (!vfxInstances.TryGetValue(key, out var state) || !ReferenceEquals(state.Revision, revision) ||
                state.Effect != effect)
            {
                var program = revision == null || document.Graphs.SequenceEqual(file.Document.Graphs)
                    ? vfxPrograms[effect.GraphId] : CompileVfx(document, effect.GraphId);
                state = new(revision, effect, program)
                {
                    Source = program.UsesContentMask ? VfxSource(document, effect) : null
                };
                vfxInstances[key] = state;
            }
            var sampling = request is null ? 0 : Stopwatch.GetTimestamp();
            var history = effect.Drivers.Count == 0 && state.Source is null ? null :
                await SampleComponentHistoryAsync(origin, target, VfxSimulation.STEPS_PER_SECOND, token, simulationToken,
                    state.Simulation.FirstSampleTick(target)).ConfigureAwait(false);
            if (request is not null && history is not null)
            {
                request.ParticleInputs += Stopwatch.GetElapsedTime(sampling);
            }

            var definitions = revision?.Properties ?? propertySet;
            PropertyFrame? Properties(double time)
            {
                if (history?.Invoke(time) is { } prepared)
                {
                    return prepared;
                }
                if (definitions?.HasLogic != true)
                {
                    return Math.Abs(time - frame.SourceSeconds) < 1e-10 ? sample.Properties : definitions?.At(time);
                }
                // Sample emissions by simulation step. The first step samples only the start and the final partial step covers time since the last full step.
                var seconds = Math.Max(0, time - origin);
                var ticks = seconds * VfxSimulation.STEPS_PER_SECOND;
                var remaining = ticks - Math.Floor(ticks);
                var window = ticks < 1e-10 ? 0 : (remaining < 1e-10 ? 1 : remaining) / VfxSimulation.STEPS_PER_SECOND;
                return definitions.At(time, token: token, eventWindow: window);
            }
            Guid? ImageId(VisualNode node)
            {
                var ids = SourceResolver.Resolve(effect, node);
                if (ids.Length == 0)
                {
                    return null;
                }
                if (images.ContainsKey(ids[0]))
                {
                    return ids[0];
                }
                return SourceResolver.Clips(document.Sequence, ids, AssetKind.Image)
                    .FirstOrDefault(c => c.AssetId is { } id && images.ContainsKey(id))?.AssetId;
            }

            VfxMask? Mask(VisualNode? node)
            {
                if (node is null || ImageId(node) is not { } id)
                {
                    return null;
                }
                if (!vfxMasks.TryGetValue(id, out var mask))
                {
                    vfxMasks.Add(id, mask = VfxRenderer.ReadMask(images[id]));
                }
                return mask;
            }

            int Events(double[] events, double from, double to) => VfxPlayback.Count(events,
                double.IsNegativeInfinity(from) ? Math.BitDecrement(origin) : origin + from, origin + to);

            var inputs = new VfxInputs
            {
                Instance = effect, TimeOffset = offset, Duration = (effect.Duration ?? SourceDuration - start) - offset,
                Mask = Mask, Texture = ImageId,
                Content = state.Source is null ? null : time => EmitFromContent(state, origin + time, Properties(origin + time)),
                Notes = (node, from, to) => Events(state.Events(node.Id, () =>
                    VfxNoteTimes(document.Sequence, SourceResolver.Resolve(effect, node))), from, to),
                Markers = (node, from, to) => Events(state.Events(node.Id, () =>
                {
                    var ids = SourceResolver.Resolve(effect, node);
                    return document.Sequence.Markers.Where(m => ids.Length == 0 || ids.Contains(m.Id)).Select(m => m.Start.TotalSeconds);
                }), from, to),
                Value = effect.Drivers.Count == 0 && effect.Bakes.Count == 0 ? null : (node, time) =>
                {
                    var name = node.Id.ToString("N");
                    if (!effect.Drivers.ContainsKey(name) && !effect.Bakes.ContainsKey(name))
                    {
                        return null;
                    }
                    return Properties(start + time)?.Read(effect.Id, name);
                }
            };
            simulationToken.ThrowIfCancellationRequested();
            var started = request is null ? 0 : Stopwatch.GetTimestamp();
            var steps = state.Simulation.AdvancedSteps;
            var restores = state.Simulation.RestoredCheckpoints;
            result = state.Simulation.Seek(target, state.Program.Bind(inputs), simulationToken,
                scrubbing: previewRecording.Value?.Seek is not null);
            if (request is not null)
            {
                request.Simulation += Stopwatch.GetElapsedTime(started);
                request.ParticleSteps += state.Simulation.AdvancedSteps - steps;
                request.ParticleRestores += (int)(state.Simulation.RestoredCheckpoints - restores);
                request.ParticlePeakCheckpointBytes = Math.Max(request.ParticlePeakCheckpointBytes,
                    state.Simulation.RetainedCheckpointBytes);
            }
            if (result.Settings.Content is not null || result.Settings.Force is not null)
            {
                // Queued draws must allow script replay history and local mask caches to expire.
                result = result with { Settings = result.Settings with { Content = null, Force = null } };
            }
        }
        finally
        {
            vfxGate.Release();
        }

        var texture = result.Settings.TextureId is { } textureId ? images.GetValueOrDefault(textureId) : null;
        Action<SKCanvas> particles = canvas => DrawVfx(canvas, result, texture, request);
        if ((effect.Material ?? result.Settings.Material) is { } material)
        {
            particles = await MaterialLayer(material, frame, particles, null, token, effect: effect,
                seconds: elapsed, properties: sample.Properties, cueMap: raster => TextMap(frame, sample, effect, raster))
                .ConfigureAwait(false);
        }
        return Compose([first, particles]);
    }

    private IEnumerable<double> VfxNoteTimes(TimelineSequence sequence, Guid[] ids)
    {
        foreach (var id in ids.Distinct())
        {
            if (scores.TryGetValue(id, out var source))
            {
                foreach (var note in source.Score.Notes)
                {
                    yield return note.Start;
                }
            }
        }
        foreach (var clip in SourceResolver.Clips(sequence, ids, AssetKind.Midi))
        {
            if (clip.AssetId is not { } id || !scores.TryGetValue(id, out var source))
            {
                continue;
            }
            var end = clip.SourceTime(clip.End);
            foreach (var note in source.Query(clip.SourceIn, end).Where(n => n.Start >= clip.SourceIn && n.Start < end))
            {
                yield return clip.Start + (note.Start - clip.SourceIn) / clip.Speed;
            }
        }
    }

    private void DrawVfx(SKCanvas canvas, VfxFrame frame, SKImage? texture, PreviewRender? request)
    {
        if (frame.Particles.Length == 0)
        {
            return;
        }
        var simplified = request?.Simplified == true;
        if (!useSkiaParticles)
        {
            try
            {
                vfxBatch ??= new(ShaderBackend.Gpu);
                vfxBatch.Draw(canvas, Size, request?.RasterSize(Size) ?? Size, frame, texture, simplified);
                return;
            }
            catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException)
            {
                vfxBatch?.Dispose();
                vfxBatch = null;
                useSkiaParticles = true;
            }
        }
        VfxRenderer.Draw(canvas, Size, frame, texture, simplified);
    }

    private void DisposeVfx()
    {
        vfxGate.Dispose();
        vfxBatch?.Dispose();
        vfxInstances.Clear();
        vfxMasks.Clear();
    }
}
