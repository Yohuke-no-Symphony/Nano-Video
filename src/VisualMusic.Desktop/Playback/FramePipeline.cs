using SkiaSharp;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Frames;
using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;
using VisualMusic.Graph;
using VisualMusic.Media;
using VisualMusic.Rendering;
using VisualMusic.Scripting;

namespace VisualMusic.Desktop.Playback;

internal sealed partial class FramePipeline : IDisposable
{
    private readonly Dictionary<Guid, DualWindowSpectrum> spectra = [];
    private readonly Dictionary<Guid, AudioSource> tracks = [];
    private readonly Dictionary<Guid, MidiSource> midi = [];
    private readonly Dictionary<Guid, float[]> waveforms = [];
    private readonly Dictionary<Guid, SKImage> images = [];
    private readonly Dictionary<Guid, RuntimeEffectPass> passes = [];
    private readonly Dictionary<Guid, ScriptWorkerClient> workers = [];
    private readonly ProjectFile file;
    private readonly FlowProgram<Action<SKCanvas>> program;
    private VisualNode[] Order => program.Nodes;
    private readonly NodeGraph graph;
    private readonly ReaderWriterLockSlim gate = new();
    private bool disposed;

    private FramePipeline(ProjectFile file)
    {
        this.file = file;
        graph = file.Document.Graph ?? NodeCatalog.Default();
        program = new(graph);
    }

    public bool SupportsConcurrentFrames => passes.Count == 0 && workers.Count == 0;
    public SKSizeI Size => new(file.Document.Width, file.Document.Height);
    public double Duration => file.Document.Range.Duration(SourceDuration);
    private double AnimationDuration => file.Document.Range.RestartAnimation ? Duration : SourceDuration;
    public double SourceDuration => file.Document.MasterId is { } id && tracks.TryGetValue(id, out var source)
        ? source.DurationSeconds : scores.Values.Select(m => m.Score.DurationSeconds).DefaultIfEmpty().Max();
    public MidiSource? Score => midi.Values.FirstOrDefault();
    public ScorePerformance? Performance(Guid id) => scores.GetValueOrDefault(id);
    public float[] Peaks(Guid id) => waveforms.GetValueOrDefault(id) ?? [];
    public double TrackLength(Guid id) => tracks.GetValueOrDefault(id)?.DurationSeconds ?? 0;
    public string MasterPath => AssetCatalog.Resolve(file, file.Document.Assets.Single(a => a.Id == file.Document.MasterId));

    public static async Task<FramePipeline> LoadAsync(ProjectFile file, CancellationToken token, bool trusted = false)
    {
        var document = file.Document;
        var expanded = Subgraphs.Expand(document.Graph ?? NodeCatalog.Default(), document.Graphs);
        var referenced = expanded.Nodes.Select(n => n.AssetId).Concat(document.Scenes.Select(s => s.ImageId)).ToHashSet();
        if (document.Timelines.Length > 1 && expanded.Nodes.Any(node => node is { Kind: "Image", AssetId: null }))
        {
            var count = Math.Max(1, document.Scenes.Length);
            referenced.UnionWith(document.Assets.Where(a => a.Kind == AssetKind.Image).Take(count).Select(a => (Guid?)a.Id));
        }
        var assets = document.Assets.Where(a => TimelineFiles.IsTrack(document, a) || referenced.Contains(a.Id) ||
            a.Kind == AssetKind.Image && (document.Timelines.Length < 2 || expanded.Nodes.Any(n => n.Kind == "Draw"))).ToArray();
        file = file with { Document = document with { Graph = expanded, Assets = assets } };
        if (!trusted && ScriptTrust.Sources(file.Document).Any())
        {
            throw new InvalidOperationException("已暂停用户代码，请先检查源码，再从「代码」菜单允许运行。");
        }
        if (AssetCatalog.BindingIssues(file.Document).FirstOrDefault() is { } missing)
        {
            throw new InvalidDataException(missing);
        }
        var pipeline = new FramePipeline(file);
        var cache = new AudioSourceCache(Path.Combine(file.DirectoryPath, "caches", "audio"));
        try
        {
            var compiled = ProjectScripts.Compile(document.Scripts, token);
            if (!compiled.Success)
            {
                throw new InvalidDataException(compiled.Message);
            }
            foreach (var node in pipeline.Order.Where(n => n.Kind is "Code" or "Draw"))
            {
                var declaration = node.ScriptId is { } scriptId && document.Scripts.Any(s => s.Id == scriptId)
                    ? compiled.Analysis(scriptId) : ScriptLanguage.Analyze(node.Source, token);
                if (!declaration.Success || !declaration.IsMethodBody &&
                    !node.Ports.SequenceEqual(declaration.Ports.Select(port => port.ToNodePort())))
                {
                    throw new InvalidDataException($"请检查「{node.Label}」的源码和端口。");
                }
                var worker = new ScriptWorkerClient();
                worker.SetProject(document.Scripts);
                pipeline.workers.Add(node.Id, worker);
            }
            foreach (var node in pipeline.Order.Where(n => n.Kind == "Shader"))
            {
                pipeline.passes.Add(node.Id, new(node.Source));
            }
            foreach (var asset in file.Document.Assets)
            {
                token.ThrowIfCancellationRequested();
                var path = AssetCatalog.Resolve(file, asset);
                if (!File.Exists(path))
                {
                    throw new FileNotFoundException($"请重新定位 {asset.Name}", path);
                }
                if (asset.Kind == AssetKind.Audio)
                {
                    var track = await cache.LoadAsync(path, token).ConfigureAwait(false);
                    pipeline.tracks.Add(asset.Id, track);
                    pipeline.waveforms.Add(asset.Id, track.GetWaveform(2048, token));
                }
                else if (asset.Kind == AssetKind.Midi)
                {
                    var scoreAsset = document.Range.RestartAnimation && document.MasterId.HasValue
                        ? asset with { OffsetSeconds = asset.OffsetSeconds - document.Range.Start } : asset;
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
                    using var bitmap = SKBitmap.Decode(path) ?? throw new InvalidDataException($"无法读取曲绘 {asset.Name}");
                    bitmap.SetImmutable();
                    pipeline.images.Add(asset.Id, SKImage.FromBitmap(bitmap));
                }
            }
            foreach (var node in pipeline.Order.Where(n => n.Kind == "DualSpectrum"))
            {
                var input = pipeline.SpectrumInput(node);
                if (input is not null && !pipeline.spectra.ContainsKey(input.Id))
                {
                    pipeline.spectra[input.Id] = await DualWindowSpectrum.LoadCachedAsync(AssetCatalog.Resolve(file, input),
                        file.Document.FrameRate, Path.Combine(file.DirectoryPath, "caches", "spectrum"), token)
                        .ConfigureAwait(false);
                }
            }
            _ = pipeline.Duration;
            return pipeline;
        }
        catch
        {
            pipeline.Dispose();
            throw;
        }
    }

    private ProjectAsset? SpectrumInput(VisualNode node)
    {
        var edge = graph.Connections.FirstOrDefault(c => c.To == node.Id && c.Input == "audio");
        var audio = Order.FirstOrDefault(n => n.Id == edge?.From && n.Kind == "Audio");
        return audio is null ? null : file.Document.Assets.FirstOrDefault(asset =>
            asset.Kind == AssetKind.Audio && asset.Id == (audio.AssetId ?? file.Document.MasterId));
    }

    public async Task<Action<SKCanvas>> EvaluateAsync(FrameContext frame, CancellationToken token)
    {
        var analysis = new Dictionary<Guid, AudioAnalysis>();
        frame = file.Document.Range.Map(frame, SourceDuration);
        var shot = SceneSample.At(file.Document.Scenes, frame.TimeSeconds, AnimationDuration);
        FrameContext? scriptFrame = null;
        async ValueTask Evaluate(FlowStep step)
        {
            var node = step.Node;
            var gain = (float)node.Gain;
            var energy = node.Kind is "Bars" or "Shader" or "Particles" or "Backdrop" ? (float)step.Number("energy") : 1f;
            Action<SKCanvas> empty = _ => { };
            void Layer(Action<SKCanvas> draw) => step.Set("layer", draw);
            switch (node.Kind)
            {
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
                    Dictionary<string, float[]>? inputSeries = null;
                    foreach (var port in node.Ports)
                    {
                        if (!port.IsOutput && port.Type == "Series" && step.Connected(port.Id))
                        {
                            inputSeries ??= [];
                            inputSeries[port.Id] = step.Input(port.Id, Array.Empty<float>());
                        }
                    }
                    scriptFrame ??= ScriptFrame(frame, shot);
                    var result = await workers[node.Id].ExecuteAsync(node.Source, scriptFrame, inputs,
                        TimeSpan.FromSeconds(10), token, series: inputSeries, scriptId: node.ScriptId).ConfigureAwait(false);
                    if (!result.Success)
                    {
                        throw new InvalidDataException(string.Join(" · ", result.Diagnostics.Select(e =>
                            $"{node.Label} ({e.Line},{e.Column}) {e.Message}")));
                    }
                    foreach (var pair in result.Outputs)
                    {
                        step.Set(pair.Key, pair.Value * node.Gain);
                    }
                    foreach (var pair in result.Layers)
                    {
                        step.Set(pair.Key, (Action<SKCanvas>)(canvas => GeometryPass.Draw(canvas, pair.Value, images)));
                    }
                    break;
                case "Midi":
                    var score = node.AssetId is { } midiId ? scores.GetValueOrDefault(midiId) : scores.Values.FirstOrDefault();
                    step.Set("notes", score);
                    break;
                case "Audio":
                    var id = node.AssetId ?? file.Document.MasterId ?? Guid.Empty;
                    if (!analysis.TryGetValue(id, out var data))
                    {
                        var offset = id == file.Document.MasterId ? 0 :
                            file.Document.Assets.FirstOrDefault(a => a.Id == id)?.OffsetSeconds ?? 0;
                        data = tracks.TryGetValue(id, out var source) ? new AudioTrack(id, source, offset).Analyze(frame.SourceSeconds, 96)
                            : AudioAnalysis.Silence(96);
                        analysis[id] = data;
                    }
                    step.Set("audio", data);
                    break;
                case "DualSpectrum":
                    var track = SpectrumInput(node);
                    var seconds = frame.SourceSeconds - (track?.Id == file.Document.MasterId ? 0 : track?.OffsetSeconds ?? 0);
                    var bands = track is null ? new float[DualWindowSpectrum.BANDS] : spectra[track.Id].SpectrumAt(seconds);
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
                    Layer(Effect(node, frame, shot, step.Input<ScorePerformance?>("notes", null),
                        step.Input("series", Array.Empty<float>()), (float)step.Number("arc")));
                    break;
                case "Notes":
                    var midiData = step.Input<ScorePerformance?>("notes", null);
                    var speed = Math.Max(1, Size.Width / 6f * gain);
                    var span = Size.Width / speed;
                    var visible = midiData?.Query(frame.TimeSeconds - span, frame.TimeSeconds + span) ?? [];
                    Layer(canvas =>
                    {
                        var spacing = Size.Height / 128f;
                        var bars = visible.Select(note => new DrawCommand(
                            Size.Width / 2f + (float)(note.Start - frame.TimeSeconds) * speed,
                            (127 - note.Pitch) * spacing, Math.Max(1, (float)(note.End - note.Start) * speed),
                            spacing, note.IsActive(frame.TimeSeconds) ? 0xFFFFCB72 : node.Color));
                        GeometryPass.Draw(canvas, bars);
                    });
                    break;
                case "Energy":
                    step.Set("energy", step.Input("audio", AudioAnalysis.Silence(0)).Energy * node.Gain);
                    break;
                case "Spectrum":
                case "Waveform":
                    var audio = step.Input("audio", AudioAnalysis.Silence(0));
                    var values = node.Kind == "Waveform" ? audio.Waveform : audio.Spectrum;
                    step.Set("series", values.Select(v => v * gain).ToArray());
                    break;
                case "Bars":
                    var spectrum = step.Input("series", Array.Empty<float>());
                    Layer(canvas => DrawBars(canvas, spectrum, gain * energy, node.Color));
                    break;
                case "Image":
                    Layer(canvas => DrawScene(canvas, shot, node.AssetId));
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
                    var motion = (float)step.Number("motion");
                    var frequencies = step.Input("series", Array.Empty<float>());
                    Layer(canvas =>
                    {
                        var pass = passes[node.Id];
                        using var surface = pass.UsesInput ? SKSurface.Create(new SKImageInfo(Size.Width, Size.Height))
                            ?? throw new InvalidOperationException("无法创建 SkSL 输入图层。") : null;
                        if (surface is not null)
                        {
                            surface.Canvas.Clear(SKColors.Transparent);
                            child(surface.Canvas);
                        }
                        using var layer = surface?.Snapshot();
                        pass.Draw(canvas, Size, frame, energy * gain, layer,
                            motion: motion, tint: node.Color, bands: frequencies);
                    });
                    break;
                default:
                    throw new InvalidDataException($"未识别的节点 {node.Label}");
            }
        }
        var picture = await program.EvaluateAsync(frame, AnimationDuration, "layer", Evaluate, Compose, token)
            .ConfigureAwait(false) as Action<SKCanvas>;
        return canvas =>
        {
            gate.EnterReadLock();
            try
            {
                if (disposed)
                {
                    return;
                }
                using var background = new SKPaint { Color = new(15, 18, 23) };
                canvas.DrawRect(SKRect.Create(Size.Width, Size.Height), background);
                picture?.Invoke(canvas);
            }
            finally
            {
                gate.ExitReadLock();
            }
        };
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
        float Pivot(string port, float center) => step.Connected(port) || step.Node.Settings.ContainsKey(port)
            ? (float)step.Number(port) : center;
        var pivotX = Pivot("pivotX", Size.Width * .5f);
        var pivotY = Pivot("pivotY", Size.Height * .5f);
        var x = (float)step.Number("x");
        var y = (float)step.Number("y");
        var scaleX = (float)step.Number("scaleX");
        var scaleY = (float)step.Number("scaleY");
        var angle = (float)step.Number("angle");
        var opacity = step.Number("opacity");
        return canvas =>
        {
            if (opacity <= 0)
            {
                return;
            }
            using var restore = new SKAutoCanvasRestore(canvas);
            canvas.Translate(x + pivotX, y + pivotY);
            canvas.RotateDegrees(angle);
            canvas.Scale(scaleX, scaleY);
            canvas.Translate(-pivotX, -pivotY);
            if (opacity < 1)
            {
                using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(opacity * 255)) };
                canvas.SaveLayer(paint);
            }
            draw(canvas);
        };
    }

    private FrameContext ScriptFrame(FrameContext frame, SceneSample shot)
    {
        var anchor = BackgroundImage(shot) is { } image
            ? shot.Anchor(new(image.Width, image.Height), Size)
            : new SKPoint(shot.Scene.AnchorX, shot.Scene.AnchorY);
        return frame with
        {
            CanvasWidth = Size.Width,
            CanvasHeight = Size.Height,
            Scene = new(shot.Index, shot.Scene.Variant, shot.Scene.Title, shot.Elapsed, shot.Duration, anchor.X, anchor.Y)
        };
    }

    private SKImage? BackgroundImage(SceneSample shot, Guid? overrideId = null)
    {
        var id = overrideId ?? shot.Scene.ImageId;
        return id.HasValue ? images.GetValueOrDefault(id.Value)
            : images.Values.ElementAtOrDefault(Math.Max(shot.Index, 0)) ?? images.Values.FirstOrDefault();
    }

    private void DrawScene(SKCanvas canvas, SceneSample shot, Guid? overrideId)
    {
        shot = shot.Background(file.Document.Scenes, AnimationDuration);
        if (shot.Opacity < 1 && shot.Index > 0)
        {
            var old = file.Document.Scenes[shot.Index - 1];
            var duration = shot.Scene.StartSeconds - old.StartSeconds;
            var previous = new SceneSample(old, shot.Index - 1, duration + shot.Elapsed, duration);
            if (BackgroundImage(previous, overrideId) is { } last)
            {
                canvas.DrawImage(last, previous.Camera(new(last.Width, last.Height), Size));
            }
        }
        if (BackgroundImage(shot, overrideId) is { } image)
        {
            using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * shot.Opacity)) };
            canvas.DrawImage(image, shot.Camera(new(image.Width, image.Height), Size),
                new SKSamplingOptions(SKFilterMode.Linear), paint);
            if (shot.Scene.CenteredTransition && shot.Opacity < 1)
            {
                paint.Color = SKColors.Black.WithAlpha((byte)(207 * MathF.Sin(MathF.PI * shot.Opacity)));
                canvas.DrawRect(SKRect.Create(Size.Width, Size.Height), paint);
            }
        }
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
            foreach (var worker in workers.Values)
            {
                worker.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            foreach (var resource in tracks.Values.Cast<IDisposable>().Concat(images.Values).Concat(passes.Values))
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
