using NanoVideo.Application.Projects;
using NanoVideo.Pipeline;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TimelineEditorViewModel
{
    private static readonly Dictionary<Guid, GraphAsset> presets = GraphPresets.All.ToDictionary(g => g.Id);
    private readonly HashSet<Guid> expanded = [];
    private readonly HashSet<Guid> closedGroups = [];
    private readonly HashSet<(Guid Timeline, Guid Clip)> inputChannels = [];
    private readonly HashSet<Guid> trackChannels = [];
    private readonly List<TimelineRow> rows = [];
    private readonly HashSet<Guid> selectedClips = [];
    private readonly Dictionary<Guid, GraphAsset> graphs = [];
    private readonly Dictionary<Guid, Transition> incoming = [];
    private readonly Dictionary<Guid, VideoTime> sourceDurations = [];
    private readonly PlaybackViewModel playback;
    private readonly Dictionary<Guid, (HashSet<Guid> Expanded, HashSet<Guid> Closed, HashSet<Guid> Channels)> views = [];
    private ProjectDocument document = ProjectDocument.CreateDefault("Timeline");
    private VideoTime contentEnd;
    private (VideoTime Time, Guid Id)[] snapPoints = [];
    private Guid? filter;
    private Clip[][] copied = [];
    private Guid? pasteTrack;
    private readonly HashSet<TimelineSelection> selectedKeys = [];

    public TimelineEditorViewModel(PlaybackViewModel playback)
    {
        this.playback = playback;
    }

    public event Action<ProjectDocument>? Edited;
    public event Action<string>? EditRejected;
    public event Action<ProjectDocument>? PreviewRequested;
    public event Action? LayoutChanged;
    public event Action? ModeChanged;
    public event Action? SelectionChanged;
    public event Action? InteractionCanceled;
    public event Action? SettingsRequested;
    public event Action<Guid>? OpenGraph;
    public event Action<Guid>? ExtractAudio;
    public event Action<Guid>? ReplaceMusicRequested;
    public event Action<Guid>? LayerEffectRequested;
    public event Action<Guid?, double, AssetTreeDrop>? PlaceRequested;
    internal Func<AssetTreeRow, TimelineSelection, bool>? CanDropComponent { get; set; }
    internal Func<AssetTreeRow, bool>? IsCurrentAsset { get; set; }
    internal Func<AssetTreeRow, bool>? CanApplyResource { get; set; }
    public event Action<Guid>? RenameRequested;
    public event Action<Guid>? TransformEffectRequested;
    public ProjectDocument Document => document;
    public Guid ProjectId { get; set; }
    public TimelineSequence Sequence => document.Sequence;
    public TimelineSelection Selection { get; private set; }
    public int CurveAxis { get; set; } = -1;
    public IReadOnlySet<Guid> SelectedClips => selectedClips;
    public IReadOnlySet<TimelineSelection> SelectedKeys => selectedKeys;
    public IReadOnlyList<TimelineRow> Rows => rows;
    public FramePipeline? Pipeline
    {
        get;
        set
        {
            field = value;
            audioAvailability.Clear();
        }
    }
    public bool HasChannels { get; private set; }
    public bool Ripple
    {
        get;
        set
        {
            field = value;
            if (value && Overwrite)
            {
                Overwrite = false;
            }
            ModeChanged?.Invoke();
        }
    }
    public bool Overwrite
    {
        get;
        set
        {
            field = value;
            if (value && Ripple)
            {
                Ripple = false;
            }
            ModeChanged?.Invoke();
        }
    }
    public bool Snap
    {
        get;
        set
        {
            field = value;
            ModeChanged?.Invoke();
        }
    }
    public Guid? FilterId => filter;
    public VideoTime Origin => document.Range.Start;
    public TimelineRange RulerRange => playback.Range.ContentDuration > 0 ? playback.Range : Range with { Start = 0 };
    public VideoTime Now => playback.Position + Origin;
    public VideoTime Frame => (double)document.FrameRate.Denominator / document.FrameRate.Numerator;
    public VideoTime End => Math.Max(Origin + playback.Range.Duration, contentEnd);
    public TimelineRange Range
    {
        get
        {
            var view = playback.Range;
            if (view.ContentDuration > 0)
            {
                return view with { Start = view.Start + Origin };
            }
            var duration = Math.Max(30, End - Origin);
            return new(duration, Origin, duration);
        }
    }

    public bool IsExpanded(Guid id) => expanded.Contains(id);
    public bool GroupClosed(Guid id) => closedGroups.Contains(id);
    public GraphAsset? Graph(Guid id) => graphs.GetValueOrDefault(id) ?? presets.GetValueOrDefault(id);
    public Transition? TransitionInto(Guid clipId) => incoming.GetValueOrDefault(clipId);
    public VideoTime? SourceDuration(Guid assetId) => sourceDurations.TryGetValue(assetId, out var value) ? value : null;

    public string EffectTitle(EffectInstance effect) => EffectLabel(effect).ToString();

    public UiLabel EffectLabel(EffectInstance effect)
    {
        if (effect.Role != EffectRole.VisualEffect && effect.Material is { } instance && Document.Resources.FirstOrDefault(r => r.Id == instance.MaterialId) is { } item)
        {
            return item.Name;
        }
        var graph = Graph(effect.GraphId);
        if (graph is null)
        {
            return UiLanguage.Resource(effect.GraphId == Guid.Empty && effect.Material is null
                ? ComponentCatalog.Get(effect.Role).LabelId : "SequenceMissing");
        }
        return GraphPresets.NameId(graph) is { } id ? UiLanguage.Resource(id) : graph.Name;
    }

    public static UiLabel ParameterLabel(GraphAsset graph, NodePort port) =>
        GraphPresets.PortId(graph, port) is { } id ? UiLanguage.Resource(id) : port.Name;

    public void Settings() => SettingsRequested?.Invoke();
    public void Open(Guid id) => OpenGraph?.Invoke(id);
    public void Rename(Guid id) => RenameRequested?.Invoke(id);
    public void Extract(Guid id) => ExtractAudio?.Invoke(id);
    public void ReplaceMusic(Guid id) => ReplaceMusicRequested?.Invoke(id);
    public void ExtractLayerEffect(Guid id) => LayerEffectRequested?.Invoke(id);
    public static bool CanExtractLayerEffect(Clip clip) => clip.HasPicture &&
        (clip.Components.Length > 0 || clip.Effects.Length > 0 || clip.Drivers.Keys.Any(key => key != nameof(Clip.Volume)) ||
            clip.Curves.Any(curve => curve.Property != nameof(Clip.Volume)));
    public void AddTransform(Guid id) => TransformEffectRequested?.Invoke(id);
    public void Drop(Guid? trackId, VideoTime time, AssetTreeDrop data)
    {
        if (data.CompositionId is { } id)
        {
            var target = Sequence.Tracks.FirstOrDefault(t => t.Id == trackId);
            if ((target is not null || trackId is null) && id != document.TimelineId &&
                document.Timelines.FirstOrDefault(t => t.Id == id) is { } composition)
            {
                PlaceComposition(composition, target, time);
            }
            return;
        }
        PlaceRequested?.Invoke(trackId, time, data);
    }
    public void Seek(VideoTime time) => playback.Seek(time - Origin);

    public void Reset()
    {
        InteractionCanceled?.Invoke();
        ClearBeatTargets();
        views.Clear();
        expanded.Clear();
        closedGroups.Clear();
        trackChannels.Clear();
        selectedClips.Clear();
        copied = [];
        copiedBoard = null;
        copiedKeys = [];
        Selection = default;
        Pipeline = null;
        filter = null;
        pasteTrack = null;
        selectedKeys.Clear();
    }

    public void Show(ProjectDocument project)
    {
        if (project.TimelineId != document.TimelineId)
        {
            InteractionCanceled?.Invoke();
            ClearBeatTargets();
            SaveAudioViews();
            views[document.TimelineId] = (new(expanded), new(closedGroups), new(trackChannels));
            expanded.Clear();
            closedGroups.Clear();
            trackChannels.Clear();
            if (views.TryGetValue(project.TimelineId, out var restored))
            {
                expanded.UnionWith(restored.Expanded);
                closedGroups.UnionWith(restored.Closed);
                trackChannels.UnionWith(restored.Channels);
            }
            filter = null;
            Pipeline = null;
            Selection = default;
            selectedClips.Clear();
            copiedKeys = [];
            pasteTrack = null;
            selectedKeys.Clear();
        }
        if (!ReferenceEquals(document.Sequence, project.Sequence))
        {
            audioAvailability.Clear();
            incoming.Clear();
            foreach (var cut in project.Sequence.Tracks.SelectMany(t => t.Transitions))
            {
                incoming[cut.RightId] = cut;
            }
            var points = new List<(VideoTime Time, Guid Id)>();
            contentEnd = 0;
            sourceDurations.Clear();
            foreach (var clip in project.Sequence.Tracks.SelectMany(t => t.Clips))
            {
                if (clip.AssetId is { } asset && clip.SourceDuration is { } duration)
                {
                    sourceDurations[asset] = duration;
                }
                points.Add((clip.Start, clip.Id));
                points.Add((clip.End, clip.Id));
                contentEnd = Math.Max(contentEnd, clip.End);
            }
            foreach (var marker in project.Sequence.Markers)
            {
                points.Add((marker.Start, marker.Id));
                if (marker.Duration > 0)
                {
                    points.Add((marker.Start + marker.Duration, marker.Id));
                }
            }
            points.Sort((a, b) => a.Time.CompareTo(b.Time));
            snapPoints = [.. points];
        }
        document = project;
        RefreshBeatTargets();
        compositionDurations.Clear();
        graphs.Clear();
        foreach (var graph in document.Graphs)
        {
            graphs[graph.Id] = graph;
        }
        if (filter.HasValue && !Sequence.Tracks.Any(t => t.Id == filter))
        {
            filter = null;
        }
        selectedClips.IntersectWith(Sequence.Tracks.SelectMany(t => t.Clips).Select(c => c.Id));
        if (pasteTrack.HasValue && !Sequence.Tracks.Any(t => t.Id == pasteTrack))
        {
            pasteTrack = null;
        }
        selectedKeys.RemoveWhere(key => !HasSelection(key));
        if (!HasSelection(Selection))
        {
            Selection = selectedKeys.FirstOrDefault();
        }
        Rebuild();
    }

    public bool HasSelection(TimelineSelection item)
    {
        if (item.MarkerId.HasValue)
        {
            return Sequence.Markers.Any(m => m.Id == item.MarkerId);
        }
        return Sequence.Tracks.FirstOrDefault(t => t.Id == item.TrackId) is { } track &&
            (!item.ClipId.HasValue || track.Clips.Any(c => c.Id == item.ClipId)) &&
            (!item.EffectId.HasValue || TimelineProperties.Instances(track).Any(e => e.Id == item.EffectId)) &&
            (!item.KeyTime.HasValue || SelectedCurve(Sequence, item)?.KeyAt(item.KeyTime.Value)?.Time == item.KeyTime) &&
            (!item.TransitionId.HasValue || track.Transitions.Any(t => t.Id == item.TransitionId));
    }

    public void ClearSelection(Guid? target = null)
    {
        pasteTrack = target ?? pasteTrack;
        Select(default);
    }

    public void Select(TimelineSelection selection, bool extend = false)
    {
        if (selection.KeyTime.HasValue || selection.ClipId.HasValue && selection.EffectId is null && selection.Property is null)
        {
            SelectMany([selection], selection.KeyTime.HasValue, extend);
            return;
        }
        selectedKeys.Clear();
        selectedClips.Clear();
        ActivateSelection(selection);
    }

    public void SelectMany(IEnumerable<TimelineSelection> items, bool keys, bool extend)
    {
        if (!extend || keys)
        {
            selectedClips.Clear();
        }
        if (!extend || !keys)
        {
            selectedKeys.Clear();
        }
        TimelineSelection primary = default;
        foreach (var item in items)
        {
            if (keys && item.KeyTime.HasValue)
            {
                if (!selectedKeys.Add(item) && extend)
                {
                    selectedKeys.Remove(item);
                    continue;
                }
            }
            else if (!keys && item.ClipId is { } clip)
            {
                if (!selectedClips.Add(clip) && extend)
                {
                    selectedClips.Remove(clip);
                    continue;
                }
            }
            else
            {
                continue;
            }
            primary = item;
        }
        if (primary == default)
        {
            primary = selectedKeys.FirstOrDefault();
            if (selectedClips.Count > 0)
            {
                primary = Sequence.Tracks.SelectMany(t => t.Clips.Where(c => selectedClips.Contains(c.Id))
                    .Select(c => new TimelineSelection(t.Id, c.Id))).FirstOrDefault();
            }
        }
        ActivateSelection(primary);
    }

    private void ActivateSelection(TimelineSelection selection)
    {
        if (selection.TrackId is { } track)
        {
            pasteTrack = track;
        }
        if (Selection with { KeyTime = null } != selection with { KeyTime = null })
        {
            CurveAxis = -1;
        }
        Selection = selection;
        SelectionChanged?.Invoke();
    }

    public void ToggleExpanded(Guid id)
    {
        var state = Sequence.Tracks.Any(t => t.Id == id && t.Kind == TrackKind.Group) ? closedGroups : expanded;
        if (!state.Add(id))
        {
            state.Remove(id);
        }
        Rebuild();
    }

    public bool ChannelsOpen(TimelineRow row) => row.InputGroup || row.Input is not null
        ? inputChannels.Contains((Document.TimelineId, row.HostId)) : row.Effect is { } effect ? expanded.Contains(effect.Id) :
        row.Clip is { } clip ? expanded.Contains(clip.Id) : trackChannels.Contains(row.Track.Id);

    public void ToggleChannels(TimelineRow row)
    {
        if (row.InputGroup || row.Input is not null)
        {
            var key = (Document.TimelineId, row.HostId);
            if (!inputChannels.Add(key))
            {
                inputChannels.Remove(key);
            }
            Rebuild();
            return;
        }
        if (row.Effect is not null || row.Clip is not null)
        {
            ToggleExpanded(row.Effect?.Id ?? row.HostId);
            return;
        }
        if (!trackChannels.Add(row.Track.Id))
        {
            trackChannels.Remove(row.Track.Id);
        }
        Rebuild();
    }

    public void Filter(Guid id)
    {
        filter = filter == id ? null : id;
        Rebuild();
    }

    public void Rebuild()
    {
        rows.Clear();
        HasChannels = false;
        var tracks = Sequence.Tracks.ToLookup(t => t.ParentId);
        var spans = new Dictionary<Guid, (VideoTime Start, VideoTime End)>();
        foreach (var track in Sequence.Tracks.Where(t => t.Clips.Length > 0 && t.ParentId.HasValue))
        {
            foreach (var parent in Sequence.Hierarchy(track).Skip(1))
            {
                var (start, end) = spans.GetValueOrDefault(parent.Id, (double.MaxValue, 0d));
                spans[parent.Id] = (Math.Min(start, track.Clips[0].Start), Math.Max(end, track.Clips[^1].End));
            }
        }
        var y = 0d;
        void Add(Track track, int depth, bool locked, Clip? clip = null, EffectInstance? effect = null,
            string? property = null, string? label = null, Transition? transition = null,
            CompositionField? input = null, bool inputGroup = false, HashSet<string>? inputKeys = null)
        {
            var owner = effect?.Id ?? clip?.Id ?? track.Id;
            var bound = property is not null && Sequence.Blackboard.Bindings.Any(b =>
                b.Address.InstancePath.Length == 0 && b.Address.Target == new PropertyReference(owner, property));
            var row = new TimelineRow(track, depth, y, locked || bound, clip, effect, property, label, transition)
            {
                Input = input, InputGroup = inputGroup
            };
            if (row.IsTrack && spans.TryGetValue(track.Id, out var span))
            {
                row = row with { SpanStart = span.Start, SpanEnd = span.End };
            }
            if (row.IsTrack)
            {
                row = row with
                {
                    TrackHeight = TrackView(track.Id).Height,
                    CanExpand = track.Kind == TrackKind.Group ||
                        track.Clips.Any(c => c.Kind != ClipKind.Midi || c.Effects.Length > 0)
                };
            }
            else if (row.Property is null)
            {
                row = row with
                {
                    CanExpand = effect is null || effect.Material is not null ||
                        ComponentCatalog.Get(effect.Role).Parameters.Length != 0 ||
                        Graph(effect.GraphId) is { } graph && Parameters(graph).Any(),
                    SummaryKeys = ChannelsOpen(row) ? [] : row.Curves
                        .Where(c => inputKeys is null || inputKeys.Contains(c.Property) == inputGroup).SelectMany(c => c.Keys)
                        .Select(k => k.Time).Where(time => time >= 0 && time <= row.Duration(End)).Distinct().Order().ToArray()
                };
            }
            else
            {
                HasChannels = true;
                row = VectorChannel(row) is { } vector
                    ? row with { DefaultVector = vector }
                    : row with { DefaultValue = ChannelValue(row) };
            }
            rows.Add(row);
            y += row.Height;
        }

        void Details(Track t, int depth, bool locked, Clip? clip)
        {
            void Instance(EffectInstance effect, Transition? transition = null)
            {
                var graph = Graph(effect.GraphId);
                Add(t, depth, locked, clip, effect, label: EffectTitle(effect), transition: transition);
                if (!expanded.Contains(effect.Id))
                {
                    return;
                }
                foreach (var parameter in ComponentCatalog.Get(effect.Role).Parameters)
                {
                    Add(t, depth + 1, locked, clip, effect, parameter.Key, UiLanguage.Get(parameter.LabelId), transition);
                }
                if (effect.Material is not null)
                {
                    foreach (var key in effect.Parameters.Keys.Union(effect.VectorParameters.Keys)
                        .Union(effect.ExtendedParameters?.Where(p => p.Value.Count == 3).Select(p => p.Key) ?? [])
                        .Union(effect.Curves.Select(c => c.Property)).Union(effect.Drivers.Keys).Union(effect.Bakes.Keys))
                    {
                        if (!TryGraphInput(effect, key, out _))
                        {
                            Add(t, depth + 1, locked, clip, effect, key, key, transition);
                        }
                    }
                    if (!effect.UsesGraph)
                    {
                        return;
                    }
                }
                if (graph is null)
                {
                    return;
                }
                foreach (var p in Parameters(graph))
                {
                    Add(t, depth + 1, locked, clip, effect, p.Id, ParameterLabel(graph, p).ToString(), transition);
                }
            }
            var incoming = clip is null ? null : TransitionInto(clip.Id);
            EffectInstance? generator = null;
            foreach (var effect in ComponentOrder.Effects(t, clip, incoming))
            {
                // Place the generator below transforms by default. Follow the effect rows when the user reorders it.
                if (generator is not null)
                {
                    Instance(generator);
                    generator = null;
                }
                if (effect.Id == clip?.Generator?.Id)
                {
                    generator = effect;
                    continue;
                }
                Instance(effect, effect.Id == incoming?.Effect.Id ? incoming : null);
            }
            if (clip?.Kind != ClipKind.Midi)
            {
                var picture = clip?.HasPicture ?? t.Kind == TrackKind.Group;
                var sound = clip?.HasSound ?? true;
                var inputs = clip?.Kind == ClipKind.Composition
                    ? TimelineBlackboardEditor.InputFields(Document, clip).Where(field => field.Animatable).ToArray() : [];
                var keys = inputs.Length == 0 ? null : inputs.Select(input => input.Address.Target.Property).ToHashSet();
                Add(t, depth, locked, clip, label: UiLanguage.Get(picture ? "SequenceTransform" : "ChannelVolume"), inputKeys: keys);
                if (clip is null ? trackChannels.Contains(t.Id) : expanded.Contains(clip.Id))
                {
                    IEnumerable<string> properties = picture ? TransformChannels.Properties : [];
                    if (clip is not null)
                    {
                        properties = properties.Concat(LayerChannels.Properties(clip).Where(p => !RigChannels.IsChannel(p)));
                    }
                    if (sound)
                    {
                        properties = properties.Append(nameof(Track.Volume));
                    }
                    foreach (var property in properties)
                    {
                        Add(t, depth + 1, locked, clip, property: property, label: UiLanguage.Get("Channel" + property));
                    }
                    if (clip?.Rig is not null)
                    {
                        foreach (var (key, label) in RigRows(clip))
                        {
                            Add(t, depth + 1, locked, clip, property: key, label: label);
                        }
                    }
                }
                if (keys is not null && clip is not null)
                {
                    Add(t, depth, locked, clip, label: UiLanguage.Get("CompositionParameters"), inputGroup: true, inputKeys: keys);
                    if (inputChannels.Contains((Document.TimelineId, clip.Id)))
                    {
                        foreach (var input in inputs)
                        {
                            Add(t, depth + 1, locked, clip, property: input.Address.Target.Property,
                                label: input.Variable!.Name, input: input);
                        }
                    }
                }
            }

            if (generator is not null)
            {
                Instance(generator);
            }
        }

        void Visit(Track t, int depth, bool inherited)
        {
            var locked = t.Locked || inherited;
            Add(t, depth, locked);
            if (t.Kind == TrackKind.Group)
            {
                if (!closedGroups.Contains(t.Id))
                {
                    Details(t, depth + 1, locked, null);
                    foreach (var child in tracks[t.Id])
                    {
                        Visit(child, depth + 1, locked);
                    }
                }
            }
            else if (expanded.Contains(t.Id))
            {
                if (t.Clips.Any(c => c.HasSound) || t.Curves.Any(c => c.Property == nameof(Track.Volume)))
                {
                    Details(t, depth + 1, locked, null);
                }
                foreach (var clip in t.Clips)
                {
                    Details(t, depth + 1, locked, clip);
                }
            }
        }
        if (Sequence.Tracks.FirstOrDefault(t => t.Id == filter) is { } only)
        {
            Visit(only, 0, TimelineProperties.IsLocked(Sequence, only));
        }
        else
        {
            foreach (var track in tracks[null])
            {
                Visit(track, 0, false);
            }
        }
        var branches = 0;
        for (var i = rows.Count - 1; i >= 0; i--)
        {
            var row = rows[i];
            var depth = Math.Min(row.Depth, TimelineRow.GUIDE_DEPTH);
            branches &= (1 << (depth + 1)) - 1;
            rows[i] = row with { Branches = branches };
            branches |= 1 << depth;
        }
        LayoutChanged?.Invoke();
    }

    public static IEnumerable<NodePort> Parameters(GraphAsset graph) =>
        Subgraphs.Ports(graph).Where(p => !p.IsOutput && p.Type is "Number" or "Vector2" or "Vector3")
            .Where(p => !graph.Graph.Nodes.Any(n => n.Id.ToString("N") == p.Id &&
                n.Settings.GetValueOrDefault("Role") == "Progress"));

    public int RowAt(double position)
    {
        var left = 0;
        var right = rows.Count;
        while (left < right)
        {
            var mid = left + (right - left) / 2;
            if (rows[mid].Top + rows[mid].Height <= position)
            {
                left = mid + 1;
            }
            else
            {
                right = mid;
            }
        }
        return left;
    }

    public void Commit(Func<TimelineSequence, TimelineSequence> edit, bool previewOnly = false) =>
        CommitProject(project => project with { Sequence = edit(project.Sequence) }, previewOnly);

    public void RestorePreview() => PreviewRequested?.Invoke(document);

    private void CommitProject(Func<ProjectDocument, ProjectDocument> edit, bool previewOnly = false)
    {
        try
        {
            var next = edit(document);
            if (previewOnly || previewingField)
            {
                PreviewRequested?.Invoke(next);
            }
            else if (next != document)
            {
                Edited?.Invoke(next);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or ArgumentException)
        {
            if (!previewOnly && !previewingField)
            {
                EditRejected?.Invoke(ex.Message);
            }
        }
    }
}
