using SkiaSharp;
using NanoVideo.Timeline;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Media;
using NanoVideo.Rendering;
using NanoVideo.Scripting;
using NanoVideo.Localization;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline : IPreviewSession, IExportSession
{
    private readonly Dictionary<Guid, DualWindowSpectrum> spectra = [];
    private readonly Dictionary<Guid, AudioSource> tracks = [];
    private readonly Dictionary<Guid, SKImage> images = [];
    private readonly Dictionary<Guid, ImportedImage> importedImages = [];
    private readonly Dictionary<Guid, RigPlayback> rigs = [];
    private readonly Dictionary<Guid, VideoSource> videos = [];
    private readonly Dictionary<(Guid Graph, Guid Node), RuntimeEffectPass> passes = [];
    private readonly Dictionary<(Guid Graph, Guid Node), ScriptWorkerClient> workers = [];
    private MusicSignals? music;
    private readonly EngineModules modules;
    private readonly ProjectFile file;
    private readonly FontResolver fonts;
    private readonly bool ownsFonts;
    private readonly ProjectDocument authored;
    private readonly bool scriptUsesDirectory;
    private readonly TimelineEngine engine;
    private readonly RenderOrder order;
    private readonly LayerSurfacePool surfaces;
    private readonly PreviewVideoFrames proxies = new();
    private readonly PreviewVideoFrames scrubFrames = PreviewVideoFrames.CreateScrubCache();
    private bool requiresOriginal;
    private bool hasParticleDrawing;
    internal bool CanScalePreview { get; private set; }
    private readonly Dictionary<Guid, FlowProgram<Action<SKCanvas>>> programs = [];
    private readonly ReaderWriterLockSlim gate = new();
    private readonly FrameSessionLifetime lifetime;
    private readonly Lazy<GpuRenderSession?> previewGpu = new(() =>
        GpuRenderSession.TryCreate(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 32, out _));
    internal GpuRenderSession? ActivePreviewGpu => previewGpu.IsValueCreated ? previewGpu.Value : null;
    private readonly Dictionary<Guid, ScorePerformance> scores = [];
    private Action<string, string, string?>? decoderSelected;

    private FramePipeline(ProjectFile file, ProjectDocument authored, ComponentHistory<ShaderPlayback, ShaderCheckpoint> checkpoints,
        EngineModules modules, FontResolver? sharedFonts, Action<FontIssue>? fontIssue)
    {
        this.modules = modules;
        shaderCheckpoints = checkpoints;
        lifetime = new(ReleaseResources);
        this.file = file;
        ownsFonts = sharedFonts is null;
        fonts = sharedFonts ?? new(FontPath, fontIssue);
        this.authored = authored;
        scriptUsesDirectory = ResourceReferences.UsesAssetDirectory(authored);
        var document = file.Document;
        engine = new(document.Sequence);
        order = new(document.Sequence, id => Material(id).RenderQueue);
        surfaces = new(Size);
        foreach (var id in ProjectReferences.Effects(document.Sequence)
            .Where(e => e.Enabled && e.UsesGraph && e.Role is EffectRole.Graph or EffectRole.Entrance or EffectRole.Exit)
            .Select(e => e.GraphId).Distinct())
        {
            var asset = modules.Resolve(document, id)
                ?? throw new InvalidDataException(LanguageCatalog.Format("PipelineMissingEffect", id));
            programs.Add(id, EffectProgramCache.Resolve(modules, asset, document.Graphs));
        }
        LoadVfx();
    }

    private readonly AsyncLocal<HashSet<Guid>?> requestedPings = new();
    public event Action<Guid>? AssetPingRequested;
    public event Action<ScriptLog>? ScriptLogged;

    private void CollectPings(ScriptResult result)
    {
        if (requestedPings.Value is { } pings)
        {
            foreach (var action in result.EditorActions)
            {
                pings.Add(action.AssetId);
            }
        }
    }

    private void PublishPings()
    {
        if (requestedPings.Value is { } pings && !lifetime.IsClosing)
        {
            foreach (var id in pings)
            {
                AssetPingRequested?.Invoke(id);
            }
        }
    }

    public AudioMix Mix { get; private set; } = AudioMix.Silent;
    public bool SupportsConcurrentFrames => componentWorker is null && passes.Count == 0 && materialPasses.Count == 0 &&
        workers.Count == 0 && videos.Count == 0 && vfxPrograms.Count == 0 &&
        compositions.Values.All(child => child.SupportsConcurrentFrames);

    // Keep feedback on its isolated surface and avoid pinning multiple decoder frames across recordings.
    public bool SupportsRecordedExport => !HasShaderHistory && videos.Count == 0 &&
        compositions.Values.All(child => child.SupportsRecordedExport);

    internal RigPlayback? RigFor(ProjectDocument document, Clip clip)
    {
        if (clip.Rig is { } instance && document.Resources == authored.Resources && rigs.TryGetValue(clip.Id, out var rig) &&
            rig.CanReuse(instance))
        {
            return rig;
        }
        return null;
    }

    public SKSizeI Size => new(file.Document.Width, file.Document.Height);
    public VideoTime Duration => file.Document.Range.Duration(SourceDuration);
    private VideoTime AnimationDuration => file.Document.Range.RestartAnimation ? Duration : SourceDuration;
    public VideoTime SourceDuration => engine.Duration;
    public ScorePerformance? Performance(Guid id) => scores.GetValueOrDefault(id);
    public string? AudioContentHash(Guid id) => tracks.GetValueOrDefault(id)?.ContentHash;
    public VideoTime TrackLength(Guid id) => tracks.GetValueOrDefault(id)?.DurationSeconds ?? 0;
    public VideoTime AudioOffset(Guid id) => videos.GetValueOrDefault(id)?.Info.AudioOffsetSeconds ?? 0;

    public static async Task<FramePipeline> LoadAsync(ProjectFile file, CancellationToken token, bool trusted = false,
        IProgress<SpectrumProgress>? spectrumProgress = null, HardwareMode decodeMode = HardwareMode.Auto,
        Action<string, string, string?>? decoderSelected = null,
        ComponentHistory<ShaderPlayback, ShaderCheckpoint>? shaderCache = null,
        Lazy<AssetReader>? scriptAssets = null, EngineModules? modules = null,
        Action<FontIssue>? fontIssue = null, FontResolver? sharedFonts = null, ProjectScripts? scriptBuild = null,
        FrameRate? animatorRate = null, bool preparePreviewFonts = false, FrameLoadPreparation? preparation = null)
    {
        var authored = file.Document;
        if (scriptAssets is null)
        {
            // Nested compositions share the logical catalog from before expansion and trimming. Projects without a script worker need no index.
            var root = file;
            scriptAssets = new(() => ScriptAssetsSession.Create(root, token));
        }
        var document = LayerEffectRuntime.Expand(BlackboardResolver.Apply(authored));
        file = file with { Document = document };
        if (!trusted && ScriptSources.Enumerate(document).Any())
        {
            throw new InvalidOperationException(LanguageCatalog.Get("PipelineScriptTrust"));
        }
        CompositionGraph.Validate(document);
        // A 4K RGBA32F history texture takes about 127 MiB. Share one budget across the composition tree to bound total cache use.
        shaderCache ??= new(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 64);
        var pipeline = new FramePipeline(file, authored, shaderCache, modules ?? EngineModules.LoadDefaults(), sharedFonts, fontIssue)
        {
            decoderSelected = decoderSelected,
            animatorRate = animatorRate ?? document.FrameRate
        };
        var cache = new AudioSourceCache(ProjectCache.Resolve(file.CacheProjectDirectory, ProjectCache.AUDIO));
        using var cancel = preparation is not null
            ? CancellationTokenSource.CreateLinkedTokenSource(token) : null;
        ProjectScripts Compile(CancellationToken cancellation) =>
            ProjectScripts.CompileProject(document.Scripts, document.Resources, resource =>
                File.ReadAllBytes(AssetDisk.Resolve(file.DirectoryPath, resource.Path)), true, cancellation, file.CacheProjectDirectory);
        try
        {
            if (preparation is not null && scriptBuild is null)
            {
                preparation.StartScripts(Compile, cancel!.Token);
            }
            var nodes = pipeline.programs.SelectMany(p => p.Value.Nodes.Select(node => (Graph: p.Key, Node: node)))
                .Concat(pipeline.vfxPrograms.SelectMany(p => p.Value.Nodes.Select(node => (Graph: p.Key, Node: node))))
                .ToArray();
            VisualNode[] CompiledNodes(Guid graphId) => pipeline.programs.TryGetValue(graphId, out var program)
                ? program.Nodes : pipeline.vfxPrograms.TryGetValue(graphId, out var vfx)
                    ? vfx.Nodes : document.Graphs.FirstOrDefault(g => g.Id == graphId)?.Graph.Nodes ?? [];
            if (AssetCatalog.BindingIssues(document, nodeTitle: NodeLabels.Title, compiledNodes: CompiledNodes)
                .FirstOrDefault() is { } missing)
            {
                throw new InvalidDataException(missing);
            }
            if (preparePreviewFonts)
            {
                _ = pipeline.PreparePreviewFontsAsync(token);
            }
            var hasProperties = pipeline.engine.HasDrivers || ProjectReferences.Components(document.Sequence).Any();
            Task<MusicSignals> LoadMusicAsync(CancellationToken cancellation)
            {
                var inputs = ProjectReferences.Components(document.Sequence).Where(c => c.Enabled)
                    .SelectMany(c => c.Music.Values).Where(driver => driver.Enabled);
                return MusicSignals.LoadAsync(file, inputs, cancellation, parallelSpectrum: preparation is not null);
            }
            if (hasProperties && preparation is not null)
            {
                // Export reads the frozen timeline and independent PCM handles while rig and material bindings load.
                preparation.StartMusic(LoadMusicAsync, cancel!.Token);
            }
            var referenced = ProjectReferences.PlaybackMedia(document, CompiledNodes);
            preparation?.ProbeFirstVideo(file, referenced, decodeMode, cancel!.Token);
            Dictionary<Guid, RigBinding> bindings = [];
            Dictionary<(Guid Rig, Guid? Pose, Guid? Motion), RigPlayback> playbacks = [];
            foreach (var clip in document.Sequence.Tracks.SelectMany(t => t.Clips).Where(c => c.Kind == ClipKind.Rig && !c.ContentDisabled))
            {
                var rig = clip.Rig ?? throw RigBinding.Invalid(clip.Name);
                var key = (rig.RigId, rig.PoseId, rig.AnimationId);
                if (rig.Mapping is not { Count: 0 } || !playbacks.TryGetValue(key, out var playback))
                {
                    playback = new RigPlayback(document, rig, bindings.GetValueOrDefault(rig.RigId), pipeline.animatorRate);
                    if (rig.Mapping is { Count: 0 })
                    {
                        playbacks.Add(key, playback);
                    }
                }
                else
                {
                    _ = playback.Evaluate(rig, 0);
                }
                if (bindings.TryAdd(rig.RigId, playback.Binding))
                {
                    var available = document.Assets.Where(a => a.Kind == AssetKind.Image).Select(a => a.Id).ToHashSet();
                    foreach (var id in playback.Binding.Asset.Images())
                    {
                        if (!available.Contains(id))
                        {
                            throw RigBinding.Invalid($"{clip.Name} · {id}");
                        }
                    }
                }
                pipeline.rigs.Add(clip.Id, playback);
            }
            pipeline.LoadShaderGraphs(referenced);
            var instances = ProjectReferences.Effects(document.Sequence).Where(e => e.Enabled)
                .Select(e => e.Material).OfType<MaterialInstance>().Concat(nodes.Select(n => n.Node.MaterialId).OfType<Guid>().Select(id => new MaterialInstance(id)));
            foreach (var instance in instances)
            {
                var material = pipeline.Material(instance.MaterialId);
                var program = pipeline.CompileMaterial(material);
                referenced.UnionWith(program.TextureBindings(instance).Select(pair => pair.Value));
            }
            if (hasProperties)
            {
                PropertyFrame.Validate(document.Sequence);
                pipeline.music = preparation is null ? await LoadMusicAsync(token).ConfigureAwait(false)
                    : await preparation.TakeMusicAsync().ConfigureAwait(false);
                pipeline.propertySet = new(document, pipeline.materials, pipeline.materialPasses, pipeline.MusicAt, pipeline.engine);
            }
            preparation?.GraphReady();
            var compiled = scriptBuild is { Success: true } && scriptBuild.MatchesRuntime(document)
                ? scriptBuild : preparation?.Scripts is { } compiling ? await compiling.ConfigureAwait(false) : Compile(token);
            preparation?.ScriptReady(document.Scripts.Any(s => s.Kind != "Shader")
                ? compiled.FromCache : null);
            if (!compiled.Success)
            {
                throw new InvalidDataException(compiled.Message);
            }
            pipeline.BindComponents(compiled, trusted, scriptAssets);
            referenced.UnionWith(pipeline.componentSources.Select(source => source.Id));
            pipeline.ValidateAnimatorOutputs();
            var projectWorker = pipeline.componentWorker;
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
                    pipeline.workers.Add((graph, node.Id), new(scriptAssets.Value));
                    continue;
                }
                if (projectWorker is null)
                {
                    projectWorker = new(scriptAssets.Value);
                    projectWorker.SetProject(compiled);
                }
                pipeline.workers.Add((graph, node.Id), projectWorker);
            }
            foreach (var (graph, node) in nodes.Where(n => n.Node.Kind == "Shader"))
            {
                if (!node.MaterialId.HasValue)
                {
                    var script = document.Scripts.FirstOrDefault(s => s.Id == node.ScriptId);
                    pipeline.passes.Add((graph, node.Id), new(ShaderIncludes.Expand(document.Resources, script?.Path ?? "", script?.Source ?? node.Source)));
                }
            }
            preparation?.BindingsReady();
            var assets = document.Assets.Where(a => referenced.Contains(a.Id));
            if (preparation is not null && assets.Any(a => a.Kind == AssetKind.Image) && assets.Any(a => a.Kind != AssetKind.Image))
            {
                // Frozen sources are independent. Keep one writer per dictionary and preserve order within each group.
                await preparation.PrepareAssetsAsync(
                    cancellation => LoadAssetsAsync(assets.Where(a => a.Kind == AssetKind.Image), cancellation),
                    cancellation => LoadAssetsAsync(assets.Where(a => a.Kind != AssetKind.Image), cancellation), token)
                    .ConfigureAwait(false);
            }
            else
            {
                await LoadAssetsAsync(assets, token).ConfigureAwait(false);
            }

            async Task LoadAssetsAsync(IEnumerable<ProjectAsset> inputs, CancellationToken cancellation)
            {
                foreach (var asset in inputs)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var path = AssetCatalog.ResolvePlayback(file, asset);
                    if (!File.Exists(path))
                    {
                        throw new FileNotFoundException(LanguageCatalog.Format("PipelineLocateAsset", asset.Name), path);
                    }
                    if (asset.Kind == AssetKind.Video)
                    {
                        var pending = preparation?.TakeProbe(asset.Id);
                        var video = await (pending ?? VideoSource.OpenAsync(path, cancellation, mode: decodeMode)).ConfigureAwait(false);
                        pipeline.videos.Add(asset.Id, video);
                        pipeline.proxies.Attach(video, file.CacheProjectDirectory, path, asset.ImportSettings);
                    }
                    if (asset.Kind == AssetKind.Audio || asset.Kind == AssetKind.Video && pipeline.videos[asset.Id].HasAudio &&
                        asset.ImportSettings?.VideoAudio != false)
                    {
                        var track = await cache.LoadAsync(path, cancellation, asset.ImportSettings).ConfigureAwait(false);
                        pipeline.tracks.Add(asset.Id, track);
                    }
                    else if (asset.Kind == AssetKind.Midi)
                    {
                        var score = await MediaImporter.OpenScoreAsync(file.CacheProjectDirectory, asset, path, cancellation).ConfigureAwait(false);
                        pipeline.scores.Add(asset.Id, new ScorePerformance(asset, score));
                    }
                    else if (asset.Kind == AssetKind.Image)
                    {
                        await pipeline.LoadImageAsync(asset, path, cancellation).ConfigureAwait(false);
                    }
                }
            }
            preparation?.AssetsReady();
            var metadata = pipeline.videos.ToDictionary(pair => pair.Key, pair => pair.Value.Info);
            async Task LoadMixAsync(CancellationToken cancellation)
            {
                pipeline.Mix = await AudioMix.LoadAsync(CompositionGraph.MixDocument(document),
                    asset => AssetCatalog.ResolvePlayback(file, asset), cancellation, cache, metadata, pipeline.tracks)
                    .ConfigureAwait(false);
            }
            Task LoadAnalysisAsync(CancellationToken cancellation) =>
                pipeline.LoadInputsAsync(cache, metadata, spectrumProgress, cancellation);
            if (preparation is null)
            {
                await LoadMixAsync(token).ConfigureAwait(false);
                await LoadAnalysisAsync(token).ConfigureAwait(false);
            }
            else
            {
                await preparation.PrepareAudioAsync(LoadMixAsync, LoadAnalysisAsync, token).ConfigureAwait(false);
            }
            await pipeline.LoadCompositionsAsync(token, trusted, spectrumProgress, decodeMode, scriptAssets, compiled).ConfigureAwait(false);
            preparation?.CompositionsReady();
            foreach (var child in pipeline.compositions.Values.Distinct())
            {
                child.ScriptLogged += log => pipeline.ScriptLogged?.Invoke(child.AtInstance(log));
            }
            _ = pipeline.Duration;
            // Multiple passes, high-precision intermediates and compute shaders may depend on integer pixel positions and adjacent texels, including in nested compositions.
            pipeline.requiresOriginal = pipeline.passes.Values.Any(shader => shader.HighPrecision || shader.UsesHistory) ||
                pipeline.materialPasses.Values.Any(material => !material.CanScalePreview || material.UsesHistory) ||
                pipeline.compositions.Values.Any(child => child.requiresOriginal);
            pipeline.CanScalePreview = !pipeline.requiresOriginal;
            pipeline.hasParticleDrawing = pipeline.vfxPrograms.Count != 0 ||
                pipeline.compositions.Values.Any(child => child.hasParticleDrawing);
            return pipeline;
        }
        catch
        {
            if (cancel is not null)
            {
                await cancel.CancelAsync().ConfigureAwait(false);
                await preparation!.DrainAsync().ConfigureAwait(false);
            }
            pipeline.Dispose();
            throw;
        }
    }

    private async ValueTask<Action<SKCanvas>> RunGraph(EffectInstance effect, FrameContext frame, TimelineSample sample,
        VideoTime local, Action<SKCanvas> first, CancellationToken token, Action<SKCanvas>? second = null, double progress = 0,
        bool historyOnly = false)
    {
        if (!effect.ActiveAt(local) || !effect.UsesGraph && effect.Material is null)
        {
            return first;
        }
        frame = EffectText(effect, frame, sample);
        SKImage? CueMap(SKSizeI raster) => TextMap(frame, sample, effect, raster);
        if (effect.Role == EffectRole.VisualEffect)
        {
            return await RunVfxAsync(effect, frame, sample, local, first, token).ConfigureAwait(false);
        }
        if (effect.Role == EffectRole.ShaderGraph && effect.UsesGraph)
        {
            return await RunShaderGraphAsync(effect, frame, sample, local, first, second, token, (float)progress)
                .ConfigureAwait(false);
        }
        if (effect.Material is { } instance)
        {
            return await MaterialLayer(instance, frame, first, second, token, (float)progress,
                effect: effect, seconds: local - effect.Start, properties: sample.Properties,
                cueMap: CueMap).ConfigureAwait(false);
        }
        var program = (evaluating.Value?.Programs ?? programs)[effect.GraphId];
        // Only an output's immediate producer can discard geometry. Upstream scripts may
        // feed a material, even when the outer track itself has no effects.
        var terminal = historyOnly && program.Nodes.FirstOrDefault(n => n.Kind == "Output") is { } sink
            ? program.InputNode(sink, "layer") : null;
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
            if (modules.Music.TryGet(node.Kind, out var renderer))
            {
                var score = step.Input("notes", default(SampledSource));
                Layer(renderer.Evaluate(Size, node, NodeLabels.Title(node),
                    score == default ? frame : frame with { AnimationSeconds = score.Seconds }, score.Notes, score.Scheme,
                    step.Input("series", Array.Empty<float>()), (float)step.Number("arc"), fonts));
                return;
            }
            switch (node.Kind)
            {
                case "EffectInput":
                    var input = node.Ports[0];
                    var role = node.Settings.GetValueOrDefault("Role");
                    step.Set("value", input.Type switch
                    {
                        "Layer" when role is null && (node.AssetId.HasValue || effect.Bindings.ContainsKey(key) ||
                            effect.Bindings.ContainsKey(node.Id.ToString())) =>
                            await BoundPicture(effect, node, sample, frame, token).ConfigureAwait(false),
                        "Layer" => role == "B" ? second ?? empty : first,
                        "Number" when role == "Progress" => progress,
                        "Number" when (effect.Drivers.ContainsKey(key) || effect.Bakes.ContainsKey(key)) && sample.Properties is { } numbers =>
                            numbers.Read(effect.Id, key, new(input.DefaultValue ?? 0)).Scalar,
                        "Vector2" when (effect.Drivers.ContainsKey(key) || effect.Bakes.ContainsKey(key)) && sample.Properties is { } vectorInputs =>
                            vectorInputs.Read(effect.Id, key, new(input.VectorDefaultValue ?? default)).Vector,
                        "Number" => AnimationCurve.Sample(effect.Curves, key, local - effect.Start,
                            effect.Parameters.GetValueOrDefault(key, input.DefaultValue ?? 0)),
                        "Vector2" => AnimationCurve.SampleVector(effect.Curves, key, local - effect.Start,
                            effect.VectorParameters.GetValueOrDefault(key, input.VectorDefaultValue ?? default)),
                        "Vector3" or "Vector4" when GraphInputDefaults.TryGet(node, out var defaults) =>
                            (effect.Drivers.ContainsKey(key) || effect.Bakes.ContainsKey(key)) && sample.Properties is { } channelInputs
                                ? channelInputs.Read(effect.Id, key, defaults)
                                : AnimationCurve.SampleValue(effect.Curves, key, local - effect.Start,
                                    effect.ExtendedParameters?.GetValueOrDefault(key, defaults) ?? defaults),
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
                        // Script properties or method bodies supply defaults for omitted ports.
                        if (step.Connected(port.Id) || node.Settings.ContainsKey(port.Id))
                        {
                            inputs[port.Id] = step.Number(port.Id);
                        }
                    }
                    Dictionary<string, Vector2>? inputVectors = null;
                    Dictionary<string, Vector3>? inputVectors3 = null;
                    Dictionary<string, float[]>? inputSeries = null;
                    foreach (var port in node.Ports)
                    {
                        if (!port.IsOutput && port.Type == "Vector2" && step.HasVector(port.Id))
                        {
                            inputVectors ??= [];
                            inputVectors[port.Id] = step.Vector(port.Id);
                        }
                        if (!port.IsOutput && port.Type == "Vector3" && (step.Connected(port.Id) || node.Settings.ContainsKey(port.Id)))
                        {
                            inputVectors3 ??= [];
                            inputVectors3[port.Id] = step.Channels(port).Vector3;
                        }
                        if (!port.IsOutput && port.Type == "Series" && step.Connected(port.Id))
                        {
                            inputSeries ??= [];
                            inputSeries[port.Id] = step.Input(port.Id, Array.Empty<float>());
                        }
                    }
                    renderRequest.Value?.BeginScript();
                    var result = await workers[(effect.GraphId, node.Id)].ExecuteGraphAsync(node.Source, frame, inputs,
                        TimeSpan.FromSeconds(10), token, historyOnly: node == terminal, series: inputSeries,
                        scriptId: node.ScriptId, vectors: inputVectors, vectors3: inputVectors3,
                        onLog: log => ScriptLogged?.Invoke(log with
                        {
                            GraphId = effect.GraphId, NodeId = node.Id, EffectId = effect.Id, TimelineId = file.Document.TimelineId
                        }))
                        .ConfigureAwait(false);
                    renderRequest.Value?.EndScript();
                    if (renderRequest.Value is { } profile)
                    {
                        profile.OmittedDrawCommands += result.OmittedDrawCommands;
                    }
                    if (!result.Success)
                    {
                        throw new InvalidDataException(string.Join(" · ", result.Diagnostics.Select(e =>
                            $"{node.Label} ({e.Line},{e.Column}) {e.Message}")));
                    }
                    CollectPings(result);
                    foreach (var pair in result.Outputs)
                    {
                        step.Set(pair.Key, pair.Value * node.Gain);
                    }
                    foreach (var pair in result.Vectors)
                    {
                        step.Set(pair.Key, pair.Value * node.Gain);
                    }
                    foreach (var pair in result.Vectors3)
                    {
                        step.Set(pair.Key, new PropertyValue(pair.Value * node.Gain));
                    }
                    foreach (var pair in result.Layers)
                    {
                        step.Set(pair.Key, await DrawCommands(pair.Value, frame, token, effect.Id, node.Id, CueMap).ConfigureAwait(false));
                    }
                    break;
                case "Midi":
                case "Audio":
                    step.Set(node.Kind == "Midi" ? "notes" : "audio", Source(sample, effect, node, node.Kind == "Audio"));
                    break;
                case "NoteGroups":
                    var source = step.Input("notes", default(SampledSource));
                    var scheme = effect.GroupOverrides.GetValueOrDefault(key) ?? node.GroupScheme;
                    step.Set("result", scheme is null ? source : source with { Scheme = scheme });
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
                        GeometryPass.Draw(canvas, bars, fonts: fonts);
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
                        ParticlePass.Draw(canvas, frame, Size, node.Color, energy * gain, node.Id.GetHashCode()));
                    break;
                case "TextCueMap":
                    var selectedCue = (int)Math.Floor(step.Number("cue"));
                    var maskSize = renderRequest.Value?.RasterSize(Size) ?? Size;
                    Layer(canvas =>
                    {
                        using var image = TextMap(frame, sample, effect, maskSize, selectedCue);
                        if (image is not null)
                        {
                            canvas.DrawImage(image, SKRect.Create(Size.Width, Size.Height));
                        }
                    });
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
                case "ApplyMaterial":
                    var applied = step.Material();
                    var appliedProgram = CompileMaterial(Material(applied.MaterialId));
                    foreach (var (name, overrides) in applied.Values)
                    {
                        if (!appliedProgram.AcceptsNumeric(name, overrides.Length))
                        {
                            throw new InvalidDataException(LanguageCatalog.Format("GraphMaterialPropertyInvalid", name));
                        }
                    }
                    Layer(await MaterialLayer(applied, frame, step.Input("input", empty), null, token, (float)progress,
                        owner: effect.Id, nodeId: node.Id, cueMap: CueMap)
                        .ConfigureAwait(false));
                    break;
                case "Shader":
                    var child = step.Input("input", empty);
                    var childB = step.Input("inputB", empty);
                    var motion = (float)step.Number("motion");
                    var phase = (float)step.Number("progress");
                    var frequencies = step.Input("series", Array.Empty<float>());
                    var parameters = new MaterialInstance(node.MaterialId ?? Guid.Empty);
                    foreach (var port in node.Ports.Where(p => !p.IsOutput && p.Id is not ("progress" or "energy" or "motion")))
                    {
                        if (port.Type == "Vector2" && step.HasVector(port.Id))
                        {
                            parameters.SetVector(port.Id, step.Vector(port.Id));
                        }
                        else if (port.Type is "Vector3" or "Vector4" && (step.Connected(port.Id) || node.Settings.ContainsKey(port.Id) ||
                            node.MaterialId is null && port.ExtendedDefaultValue.HasValue))
                        {
                            parameters.SetVector(port.Id, step.Channels(port).ToFloats());
                        }
                        else if (port.Type == "Number" && (step.Connected(port.Id) || node.Settings.ContainsKey(port.Id) || node.MaterialId is null && port.DefaultValue.HasValue))
                        {
                            parameters.SetFloat(port.Id, (float)step.Number(port.Id));
                        }
                    }
                    if (node.MaterialId.HasValue)
                    {
                        Layer(await MaterialLayer(parameters, frame, child, childB, token, phase, energy * gain,
                            motion, node.Color, frequencies, owner: effect.Id, nodeId: node.Id, cueMap: CueMap).ConfigureAwait(false));
                        break;
                    }
                    var pass = passes[(effect.GraphId, node.Id)];
                    // Drawing callbacks may run after this node finishes evaluating. Capture this frame's parameters now.
                    var vectors = pass.VectorUniforms.Count == 0 ? null :
                        pass.VectorUniforms.ToDictionary(name => name, name => step.Vector(name));
                    var request = renderRequest.Value;
                    var raster = request?.RasterSize(Size) ?? Size;
                    Layer(ScheduleShader(new(effect.Id, node.Id, Guid.Empty), frame.FrameIndex, pass.UsesHistory,
                        (canvas, history) => surfaces.WithInput(pass.UsesInput ? child : null, layer =>
                        surfaces.WithInput(pass.UsesInputB ? childB : null, layerB =>
                        {
                            request?.BeginShader();
                            using var map = pass.UsesTextMap ? CueMap(raster) : null;
                            Dictionary<string, SKImage>? textures = map is null ? null : new() { ["nv_cueMap"] = map };
                            if (canvas is null)
                            {
                                pass.Advance(raster, frame, energy * gain, history!, layer, motion: motion, tint: node.Color,
                                    bands: frequencies, inputB: layerB, progress: phase, vectors: vectors, values: parameters.Values,
                                    textures: textures, transfers: request?.Transfers);
                            }
                            else
                            {
                                pass.Draw(canvas, raster, frame, energy * gain, layer, motion: motion, tint: node.Color,
                                    bands: frequencies, inputB: layerB, progress: phase, vectors: vectors, values: parameters.Values,
                                    destination: Size, history: history, textures: textures, transfers: request?.Transfers);
                            }
                            request?.EndShader(pass.Backend);
                        }, raster), raster)));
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

    public void Dispose() => lifetime.Dispose();

    private void ReleaseResources()
    {
        gate.EnterWriteLock();
        try
        {
            DisposeShaderPlayback();
            DisposeAnimatorHistory();
            DisposeVfx();
            music?.Dispose();
            foreach (var worker in workers.Values.Append(componentWorker).OfType<ScriptWorkerClient>().Distinct())
            {
                worker.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            foreach (var source in combined.Values.Concat(componentMixes.Values))
            {
                source.Mix?.Dispose();
            }
            foreach (var child in compositions.Values.Distinct())
            {
                child.Dispose();
            }
            foreach (var pass in materialPasses.Values)
            {
                pass.Dispose();
            }
            if (ownsFonts)
            {
                fonts.Dispose();
            }
            surfaces.Dispose();
            if (previewGpu.IsValueCreated)
            {
                previewGpu.Value?.Dispose();
            }
            proxies.Clear();
            scrubFrames.Clear();
            Mix.Dispose();
            foreach (var resource in tracks.Values.Cast<IDisposable>().Concat(importedImages.Values).Concat(passes.Values).Concat(videos.Values))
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
