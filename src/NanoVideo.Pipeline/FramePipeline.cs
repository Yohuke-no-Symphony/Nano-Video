using SkiaSharp;
using NanoVideo.Timeline;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Media;
using NanoVideo.Rendering;
using NanoVideo.Scripting;
using NanoVideo.Localization;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline : IDisposable
{
    private readonly Dictionary<Guid, DualWindowSpectrum> spectra = [];
    private readonly Dictionary<Guid, AudioSource> tracks = [];
    private readonly Dictionary<Guid, MidiSource> midi = [];
    private readonly Dictionary<Guid, float[]> waveforms = [];
    private readonly Dictionary<Guid, SKImage> images = [];
    private readonly Dictionary<Guid, VideoSource> videos = [];
    private readonly Dictionary<(Guid Graph, Guid Node), RuntimeEffectPass> passes = [];
    private readonly Dictionary<(Guid Graph, Guid Node), ScriptWorkerClient> workers = [];
    private readonly ProjectFile file;
    private readonly TimelineEngine engine;
    private readonly LayerSurfacePool surfaces;
    private readonly Dictionary<Guid, FlowProgram<Action<SKCanvas>>> programs = [];
    private readonly ReaderWriterLockSlim gate = new();
    private bool disposed;
    private Action<string, string, string?>? decoderSelected;

    private FramePipeline(ProjectFile file)
    {
        this.file = file;
        var document = file.Document;
        engine = new(document.Sequence);
        surfaces = new(Size);
        foreach (var id in ProjectReferences.Effects(document.Sequence).Where(e => e.Enabled).Select(e => e.GraphId).Distinct())
        {
            var asset = document.Graphs.FirstOrDefault(g => g.Id == id)
                ?? TransitionPresets.All.FirstOrDefault(g => g.Id == id)
                ?? throw new InvalidDataException(LanguageCatalog.Format("PipelineMissingEffect", id));
            programs.Add(id, EffectProgramCache.Resolve(asset, document.Graphs));
        }
    }

    public AudioMix Mix { get; private set; } = AudioMix.Silent;
    public bool SupportsConcurrentFrames => passes.Count == 0 && workers.Count == 0 && videos.Count == 0 &&
        compositions.Values.All(child => child.SupportsConcurrentFrames);
    public SKSizeI Size => new(file.Document.Width, file.Document.Height);
    public double Duration => file.Document.Range.Duration(SourceDuration);
    private double AnimationDuration => file.Document.Range.RestartAnimation ? Duration : SourceDuration;
    public double SourceDuration => engine.Duration;
    public MidiSource? Score => midi.Values.FirstOrDefault();
    public ScorePerformance? Performance(Guid id) => scores.GetValueOrDefault(id);
    public float[] Peaks(Guid id) => waveforms.GetValueOrDefault(id) ?? [];
    public double TrackLength(Guid id) => tracks.GetValueOrDefault(id)?.DurationSeconds ?? 0;
    public double AudioOffset(Guid id) => videos.GetValueOrDefault(id)?.Info.AudioOffsetSeconds ?? 0;

    public static async Task<FramePipeline> LoadAsync(ProjectFile file, CancellationToken token, bool trusted = false,
        IProgress<SpectrumProgress>? spectrumProgress = null, HardwareMode decodeMode = HardwareMode.Auto,
        Action<string, string, string?>? decoderSelected = null)
    {
        var document = file.Document;
        if (!trusted && ScriptSources.Enumerate(file.Document).Any())
        {
            throw new InvalidOperationException(LanguageCatalog.Get("PipelineScriptTrust"));
        }
        if (AssetCatalog.BindingIssues(file.Document, nodeTitle: NodeLabels.Title).FirstOrDefault() is { } missing)
        {
            throw new InvalidDataException(missing);
        }
        CompositionGraph.Validate(document);
        var pipeline = new FramePipeline(file) { decoderSelected = decoderSelected };
        var cache = new AudioSourceCache(Path.Combine(file.DirectoryPath, "caches", "audio"));
        try
        {
            var nodes = pipeline.programs.SelectMany(p => p.Value.Nodes.Select(node => (Graph: p.Key, Node: node))).ToArray();
            var referenced = ProjectReferences.Media(document.Sequence).ToHashSet();
            referenced.UnionWith(nodes.Select(pair => pair.Node.AssetId).OfType<Guid>());
            var compiled = ProjectScripts.Compile(document.Scripts, token);
            if (!compiled.Success)
            {
                throw new InvalidDataException(compiled.Message);
            }
            ScriptWorkerClient? projectWorker = null;
            foreach (var (graph, node) in nodes.Where(n => n.Node.Kind is "Code" or "Draw"))
            {
                var script = compiled.Scripts.FirstOrDefault(s => s.Id == node.ScriptId);
                var declaration = script is null ? ScriptLanguage.Analyze(node.Source, token) : compiled.Analysis(script.Id);
                if (!declaration.Success || !declaration.IsMethodBody &&
                    !node.Ports.SequenceEqual(declaration.Ports.Select(port => port.ToNodePort())))
                {
                    throw new InvalidDataException(LanguageCatalog.Format("PipelineCheckScript", NodeLabels.Title(node)));
                }
                if (script is null)
                {
                    pipeline.workers.Add((graph, node.Id), new());
                    continue;
                }
                if (projectWorker is null)
                {
                    projectWorker = new();
                    projectWorker.SetProject(compiled.Scripts);
                }
                pipeline.workers.Add((graph, node.Id), projectWorker);
            }
            foreach (var (graph, node) in nodes.Where(n => n.Node.Kind == "Shader"))
            {
                pipeline.passes.Add((graph, node.Id), new(node.Source));
            }
            foreach (var asset in document.Assets.Where(a => referenced.Contains(a.Id)))
            {
                token.ThrowIfCancellationRequested();
                var path = AssetCatalog.Resolve(file, asset);
                if (!File.Exists(path))
                {
                    throw new FileNotFoundException(LanguageCatalog.Format("PipelineLocateAsset", asset.Name), path);
                }
                if (asset.Kind == AssetKind.Video)
                {
                    pipeline.videos.Add(asset.Id, await VideoSource.OpenAsync(path, token, mode: decodeMode).ConfigureAwait(false));
                }
                if (asset.Kind == AssetKind.Audio || asset.Kind == AssetKind.Video && pipeline.videos[asset.Id].HasAudio)
                {
                    var track = await cache.LoadAsync(path, token).ConfigureAwait(false);
                    pipeline.tracks.Add(asset.Id, track);
                    pipeline.waveforms.Add(asset.Id, track.GetWaveform(2048, token));
                }
                else if (asset.Kind == AssetKind.Midi)
                {
                    var scoreAsset = asset with { OffsetSeconds = 0 };
                    if (Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase))
                    {
                        var events = await Task.Run(() => ScorePerformance.FromEvents(scoreAsset, path), token).ConfigureAwait(false);
                        pipeline.scores.Add(asset.Id, events);
                    }
                    else
                    {
                        var source = await MidiSource.LoadAsync(path, scoreAsset.OffsetSeconds, token).ConfigureAwait(false);
                        pipeline.midi.Add(asset.Id, source);
                        pipeline.scores.Add(asset.Id, ScorePerformance.FromMidi(scoreAsset, source));
                    }
                }
                else if (asset.Kind == AssetKind.Image)
                {
                    using var bitmap = SKBitmap.Decode(path) ?? throw new InvalidDataException(LanguageCatalog.Format("PipelineReadArtwork", asset.Name));
                    bitmap.SetImmutable();
                    pipeline.images.Add(asset.Id, SKImage.FromBitmap(bitmap));
                }
            }
            var metadata = pipeline.videos.ToDictionary(pair => pair.Key, pair => pair.Value.Info);
            pipeline.Mix = await AudioMix.LoadAsync(CompositionGraph.MixDocument(document),
                asset => AssetCatalog.Resolve(file, asset), token, cache, metadata)
                .ConfigureAwait(false);
            await pipeline.LoadInputsAsync(cache, metadata, spectrumProgress, token).ConfigureAwait(false);
            await pipeline.LoadCompositionsAsync(token, trusted, spectrumProgress, decodeMode).ConfigureAwait(false);
            _ = pipeline.Duration;
            return pipeline;
        }
        catch
        {
            pipeline.Dispose();
            throw;
        }
    }

    private async ValueTask<Action<SKCanvas>> RunGraph(EffectInstance effect, FrameContext frame, TimelineSample sample,
        double local, Action<SKCanvas> first, CancellationToken token, Action<SKCanvas>? second = null, double progress = 0)
    {
        if (!effect.Enabled || local < effect.Start || effect.Duration is { } length && local >= effect.Start + length)
        {
            return first;
        }
        var program = (evaluating.Value?.Programs ?? programs)[effect.GraphId];
        sample = pictureRequest.Value?.Sample ?? sample;
        frame = frame with { Anchor = Anchor(sample, effect.Sources("Anchor")) };
        async ValueTask Evaluate(FlowStep step)
        {
            var node = step.Node;
            var key = node.Id.ToString("N");
            var gain = (float)node.Gain;
            var energy = node.Kind is "Bars" or "Shader" or "Particles" or "Backdrop" ? (float)step.Number("energy") : 1f;
            Action<SKCanvas> empty = _ => { };
            void Layer(Action<SKCanvas> draw) => step.Set("layer", draw);
            switch (node.Kind)
            {
                case "EffectInput":
                    var input = node.Ports[0];
                    var role = node.Settings.GetValueOrDefault("Role");
                    step.Set("value", input.Type switch
                    {
                        "Layer" when role is null && effect.Bindings.ContainsKey(key) =>
                            await BoundPicture(effect, node, sample, frame, token).ConfigureAwait(false),
                        "Layer" => role == "B" ? second ?? empty : first,
                        "Number" when role == "Progress" => progress,
                        "Number" => AnimationCurve.Sample(effect.Curves, key, local - effect.Start,
                            effect.Parameters.GetValueOrDefault(key, input.DefaultValue ?? 0)),
                        "Vector2" => AnimationCurve.SampleVector(effect.Curves, key, local - effect.Start,
                            effect.VectorParameters.GetValueOrDefault(key, input.VectorDefaultValue ?? default)),
                        "Audio" or "Notes" => Source(sample, effect, node, input.Type == "Audio"),
                        _ => throw new InvalidDataException(LanguageCatalog.Format("PipelineInvalidInterface", NodeLabels.Title(node)))
                    });
                    break;
                case "Marker":
                    QueryMarker(step, effect.Bindings.GetValueOrDefault(key, node.AssetId ?? Guid.Empty), sample, frame.FrameRate);
                    break;
                case "Code":
                case "Draw":
                    var inputs = new Dictionary<string, double>();
                    foreach (var port in NodeInputs.Numbers(node))
                    {
                        // 缺省端口由脚本属性或方法体自身处理。
                        if (step.Connected(port.Id) || node.Settings.ContainsKey(port.Id))
                        {
                            inputs[port.Id] = step.Number(port.Id);
                        }
                    }
                    Dictionary<string, Vector2>? inputVectors = null;
                    Dictionary<string, float[]>? inputSeries = null;
                    foreach (var port in node.Ports)
                    {
                        if (!port.IsOutput && port.Type == "Vector2" && step.HasVector(port.Id))
                        {
                            inputVectors ??= [];
                            inputVectors[port.Id] = step.Vector(port.Id);
                        }
                        if (!port.IsOutput && port.Type == "Series" && step.Connected(port.Id))
                        {
                            inputSeries ??= [];
                            inputSeries[port.Id] = step.Input(port.Id, Array.Empty<float>());
                        }
                    }
                    var result = await workers[(effect.GraphId, node.Id)].ExecuteAsync(node.Source, frame, inputs,
                        TimeSpan.FromSeconds(10), token, series: inputSeries, scriptId: node.ScriptId, vectors: inputVectors)
                        .ConfigureAwait(false);
                    if (!result.Success)
                    {
                        throw new InvalidDataException(string.Join(" · ", result.Diagnostics.Select(e =>
                            $"{node.Label} ({e.Line},{e.Column}) {e.Message}")));
                    }
                    foreach (var pair in result.Outputs)
                    {
                        step.Set(pair.Key, pair.Value * node.Gain);
                    }
                    foreach (var pair in result.Vectors)
                    {
                        step.Set(pair.Key, pair.Value * node.Gain);
                    }
                    foreach (var pair in result.Layers)
                    {
                        step.Set(pair.Key, (Action<SKCanvas>)(canvas => GeometryPass.Draw(canvas, pair.Value, images)));
                    }
                    break;
                case "Midi":
                case "Audio":
                    step.Set(node.Kind == "Midi" ? "notes" : "audio", Source(sample, effect, node, node.Kind == "Audio"));
                    break;
                case "DualSpectrum":
                    var bands = step.Input("audio", default(SampledSource)).Bands();
                    if (gain != 1)
                    {
                        for (var i = 0; i < bands.Length; i++)
                        {
                            bands[i] *= gain;
                        }
                    }
                    step.Set("series", bands);
                    break;
                case "Stage":
                case "Lanes":
                case "MirrorSpectrum":
                case "Ring":
                case "MarchBars":
                    var score = step.Input("notes", default(SampledSource));
                    Layer(Effect(node, score == default ? frame : frame with { AnimationSeconds = score.Seconds },
                        score.Notes,
                        step.Input("series", Array.Empty<float>()), (float)step.Number("arc")));
                    break;
                case "Notes":
                    var notes = step.Input("notes", default(SampledSource));
                    var midiData = notes.Notes;
                    var speed = Math.Max(1, Size.Width / 6f * gain);
                    var span = Size.Width / speed;
                    var visible = midiData?.Query(notes.Seconds - span, notes.Seconds + span) ?? [];
                    Layer(canvas =>
                    {
                        var spacing = Size.Height / 128f;
                        var bars = visible.Select(note => new DrawCommand(
                            Size.Width / 2f + (float)(note.Start - notes.Seconds) * speed,
                            (127 - note.Pitch) * spacing, Math.Max(1, (float)(note.End - note.Start) * speed),
                            spacing, note.IsActive(notes.Seconds) ? 0xFFFFCB72 : node.Color));
                        GeometryPass.Draw(canvas, bars);
                    });
                    break;
                case "Energy":
                    step.Set("energy", step.Input("audio", default(SampledSource)).Analyze().Energy * node.Gain);
                    break;
                case "Spectrum":
                case "Waveform":
                    var audio = step.Input("audio", default(SampledSource)).Analyze();
                    var values = node.Kind == "Waveform" ? audio.Waveform : audio.Spectrum;
                    step.Set("series", values.Select(v => v * gain).ToArray());
                    break;
                case "Bars":
                    var spectrum = step.Input("series", Array.Empty<float>());
                    Layer(canvas => DrawBars(canvas, spectrum, gain * energy, node.Color));
                    break;
                case "Image":
                    Layer(await BoundPicture(effect, node, sample, frame, token).ConfigureAwait(false));
                    break;
                case "LayerProperties":
                    QueryLayer(step, sample, effect.Sources(key));
                    break;
                case "Backdrop":
                    var speedFactor = (float)step.Number("motion");
                    var series = step.Input("series", Array.Empty<float>());
                    Layer(canvas => Backdrop.Draw(canvas, Size, frame, node, energy, speedFactor, series));
                    break;
                case "Particles":
                    Layer(canvas =>
                        LayerPass.Particles(canvas, frame, Size, node.Color, energy * gain, node.Id.GetHashCode()));
                    break;
                case "Mask":
                    var sourceLayer = step.Input("input", empty);
                    var mask = step.Input("mask", empty);
                    Layer(canvas => LayerPass.Mask(canvas, sourceLayer, mask));
                    break;
                case "Transform":
                    Layer(Transform(step, step.Input("input", empty)));
                    break;
                case "Blend":
                    var bottom = step.Input("bottom", empty);
                    var top = step.Input("top", empty);
                    Layer(canvas =>
                    {
                        bottom(canvas);
                        top(canvas);
                    });
                    break;
                case "Shader":
                    var child = step.Input("input", empty);
                    var childB = step.Input("inputB", empty);
                    var motion = (float)step.Number("motion");
                    var phase = (float)step.Number("progress");
                    var frequencies = step.Input("series", Array.Empty<float>());
                    var pass = passes[(effect.GraphId, node.Id)];
                    // 绘制回调可能晚于当前节点求值，先捕获本帧的参数。
                    var vectors = pass.VectorUniforms.Count == 0 ? null :
                        pass.VectorUniforms.ToDictionary(name => name, name => step.Vector(name));
                    Layer(canvas => surfaces.WithInput(pass.UsesInput ? child : null, layer =>
                        surfaces.WithInput(pass.UsesInputB ? childB : null, layerB =>
                            pass.Draw(canvas, Size, frame, energy * gain, layer, motion: motion, tint: node.Color,
                                bands: frequencies, inputB: layerB, progress: phase, vectors: vectors))));
                    break;
                default:
                    throw new InvalidDataException(LanguageCatalog.Format("GraphUnknownNode", NodeLabels.Title(node)));
            }
        }
        var picture = await program.EvaluateAsync(frame, AnimationDuration, "layer", Evaluate, Compose, token)
            .ConfigureAwait(false) as Action<SKCanvas>;
        return picture ?? (_ => { });
    }

    private static Action<SKCanvas> Compose(IReadOnlyList<Action<SKCanvas>> layers) => canvas =>
    {
        foreach (var layer in layers)
        {
            layer(canvas);
        }
    };

    private Action<SKCanvas> Transform(FlowStep step, Action<SKCanvas> draw)
    {
        var pivot = step.Vector("pivot", new(Size.Width * .5, Size.Height * .5));
        var position = step.Vector("position");
        var scale = step.Vector("scale", new(1, 1));
        var angle = (float)step.Number("angle");
        var opacity = step.Number("opacity");
        return canvas =>
        {
            if (opacity <= 0)
            {
                return;
            }
            using var restore = new SKAutoCanvasRestore(canvas);
            canvas.Translate((float)(position.X + pivot.X), (float)(position.Y + pivot.Y));
            canvas.RotateDegrees(angle);
            canvas.Scale((float)scale.X, (float)scale.Y);
            canvas.Translate(-(float)pivot.X, -(float)pivot.Y);
            if (opacity < 1)
            {
                using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(opacity * 255)) };
                canvas.SaveLayer(paint);
            }
            draw(canvas);
        };
    }

    private void DrawBars(SKCanvas canvas, float[] values, float gain, uint color)
    {
        using var paint = new SKPaint { IsAntialias = true, Color = new(color) };
        var spacing = Size.Width * .86f / Math.Max(1, values.Length);
        for (var i = 0; i < values.Length; i++)
        {
            var h = Size.Height * (.004f + Math.Clamp(MathF.Sqrt(Math.Abs(values[i])) * gain, 0, 1) * .55f);
            var x = Size.Width * .07f + i * spacing;
            canvas.DrawRoundRect(x, Size.Height * .66f - h, spacing * .7f, h, spacing * .25f, spacing * .25f, paint);
        }
    }

    public void Dispose()
    {
        gate.EnterWriteLock();
        try
        {
            if (disposed)
            {
                return;
            }
            disposed = true;
            foreach (var worker in workers.Values.Distinct())
            {
                worker.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            foreach (var source in combined.Values)
            {
                source.Mix?.Dispose();
            }
            foreach (var child in compositions.Values.Distinct())
            {
                child.Dispose();
            }
            surfaces.Dispose();
            Mix.Dispose();
            foreach (var resource in tracks.Values.Cast<IDisposable>().Concat(images.Values).Concat(passes.Values).Concat(videos.Values))
            {
                resource.Dispose();
            }
        }
        finally
        {
            gate.ExitWriteLock();
        }
    }
}
