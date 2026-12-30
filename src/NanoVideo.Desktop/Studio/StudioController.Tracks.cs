using NanoVideo.Pipeline;
using Avalonia.Controls;
using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Media;
using NanoVideo.Timeline;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private TimelinePanel tracks = null!;
    private bool editingEffectInput;

    private TimelineEditorViewModel SequenceEditor => transport.Editor;

    private void InitializeSequenceEditor()
    {
        SequenceEditor.Edited += Edit;
        SequenceEditor.ComponentRules = () => ScriptRules;
        SequenceEditor.CanApplyResource = row => assets.Model.Find(row.Id) == row && !row.Missing && !row.ReadOnly &&
            row.Resource is { } resource && Document.Resources.Contains(resource) &&
            (File is null || System.IO.File.Exists(row.FilePath));
        SequenceEditor.SettingsRequested += () => _ = RunAsync(TimelineSettingsAsync);
        SequenceEditor.SelectionChanged += () =>
        {
            var selection = SequenceEditor.Selection;
            if (selection == default && selectedNode.HasValue)
            {
                editor.ClearSelection();
            }
            FollowTimelineSelection(selection);
            if (selectedNode.HasValue && SequenceEditor.Selection != default)
            {
                editor.ClearSelection();
            }
            else
            {
                InspectTimelineSelection(selection);
            }
        };
        SequenceEditor.OpenGraph += id => OpenGraphFile(id, fromTimeline: true);
        SequenceEditor.PlaceRequested += (track, time, drop) => _ = RunAsync(() => PlaceAsync(track, time, drop));
        SequenceEditor.RenameRequested += id => _ = RunAsync(() => RenameTrackAsync(id));
        SequenceEditor.ExtractAudio += id => _ = RunAsync(() => ExtractAudioAsync(id));
        SequenceEditor.ReplaceMusicRequested += id => _ = RunAsync(() => ReplaceMusicAsync(id));
        SequenceEditor.LayerEffectRequested += id => _ = RunAsync(() => ShowLayerEffectAsync(id));
        SequenceEditor.ExtractCompositionRequested += (track, clips) =>
            _ = RunAsync(() => EditCompositionResourceAsync(null, track, clips));
        SequenceEditor.DetachCompositionRequested += id => _ = RunAsync(() => DetachCompositionAsync(id));
        SequenceEditor.TransformEffectRequested += id => _ = RunAsync(() => AddTransformAsync(id));
        var audio = new TimelineAudioView(host.AudioLibrary, SequenceEditor, Operations.Id, tracks.RefreshMedia);
        Opened += () =>
        {
            SequenceEditor.Reset();
            SequenceEditor.ConfigureAudioViews(host.DirectoryPath, File!.Path);
        };
        Window.Closed += (_, _) =>
        {
            SequenceEditor.SaveAudioViews();
            audio.Clear();
        };
        Persisted += () => SequenceEditor.Show(Document);
        Persisted += RecordSavedEffects;
        Window.Closed += (_, _) => Persisted -= RecordSavedEffects;
        Changed += () =>
        {
            SequenceEditor.Show(Document);
            InspectSelection();
        };
        SequenceEditor.Show(Document);
    }

    private void ShowTracks(FramePipeline current)
    {
        SequenceEditor.Pipeline = current;
        SequenceEditor.AudioView!.Show(File!, current);
        tracks.RefreshMedia();
    }

    private async Task RenameTrackAsync(Guid id)
    {
        var track = Document.Sequence.Tracks.Single(t => t.Id == id);
        var name = new TextBox { Text = track.Name };
        var actions = Row();
        var dialog = Dialog(UiLanguage.Get("SequenceRename"), Column(name, actions), 355);
        var accept = Button(UiLanguage.Get("Ok"), () => dialog.Close(true), true);
        accept.IsDefault = true;
        actions.Children.AddRange([accept, Button(UiLanguage.Get("Cancel"), () => dialog.Close(false))]);
        dialog.Opened += (_, _) =>
        {
            name.Focus();
            name.SelectAll();
        };
        if (await dialog.ShowDialog<bool>(Window))
        {
            SequenceEditor.Commit(s => TimelineProperties.ChangeTrack(s, id, t => t with { Name = name.Text?.Trim() ?? "" }));
        }
    }

    internal async Task PlaceAsync(Guid? target, double time, AssetTreeDrop data)
    {
        if (data.ComponentScriptId is { } scriptId)
        {
            DropComponent(scriptId, new(target, data.ClipId));
            return;
        }
        if (data.ResourceId is { } id && data.ClipId is { } clipId && target is { } trackId)
        {
            var selection = new TimelineSelection(trackId, clipId);
            if (SequenceEditor.HasSelection(selection) && assets.Model.Find(id) is { } item &&
                SequenceEditor.CanApplyResource?.Invoke(item) == true &&
                Document.Sequence.Tracks.FirstOrDefault(t => t.Id == trackId) is { } owner &&
                !TimelineProperties.IsLocked(Document.Sequence, owner))
            {
                SequenceEditor.Select(selection);
                assets.ApplyResource(id);
            }
            return;
        }
        if (data.GraphId is { } graphId && SequenceEditor.Graph(graphId) is { } graph)
        {
            if (graph.Definition == null)
            {
                SequenceEditor.PlaceGraph(graph, target, time, data);
            }
            else if (data.ClipId is { } layer && await BindLayerEffectAsync(graph, layer) is { } instance)
            {
                SequenceEditor.PlaceGraph(graph, target, time, data, instance);
            }
            return;
        }

        if (data.Paths.Any(path => !SequenceEditor.AcceptsMedia(target, AssetCatalog.CandidateKind(path))))
        {
            return;
        }
        var selected = default(TimelineSelection);
        if (data.Media is { Length: > 0 } media)
        {
            if (File is not { } current || media.Any(asset => !current.Document.Assets.Contains(asset) ||
                !SequenceEditor.AcceptsMedia(target, asset.Kind)))
            {
                return;
            }
            var placed = await Operations.RunAsync("Tasks.ReadMedia", async context =>
            {
                var next = await Prepare(current, media, context);
                if (!ReferenceEquals(File, current))
                {
                    return false;
                }
                context.EnterCommit();
                Edit(next, null, timelineAction: "HistoryPlace");
                return true;
            }, canCancel: true);
            if (!placed)
            {
                return;
            }
        }
        else if ((await ImportMediaAsync(data.Paths, false, place: Prepare)).Length == 0)
        {
            return;
        }
        SequenceEditor.Select(selected);

        async Task<ProjectDocument> Prepare(ProjectFile file, ProjectAsset[] media, StudioTaskContext context,
            IReadOnlyDictionary<Guid, string>? sources = null)
        {
            var next = await PlaceMediaAsync(file, media, target, time, context, data.Source, data.Mode, sources);
            var existing = file.Document.Sequence.Tracks.SelectMany(t => t.Clips).Select(c => c.Id).ToHashSet();
            selected = next.Sequence.Tracks.Where(track => target is null || target == track.Id).SelectMany(track => track.Clips
                .Where(clip => Math.Abs(clip.Start - time) < 1e-8 && !existing.Contains(clip.Id) && clip.AssetId == media[0].Id)
                .Select(clip => new TimelineSelection(track.Id, clip.Id))).First();
            return next;
        }
    }

    private async Task<ProjectDocument> PlaceMediaAsync(ProjectFile file, ProjectAsset[] media, Guid? target, double time,
        StudioTaskContext context, SourceSelection? selection = null, SourcePlacement mode = SourcePlacement.Place,
        IReadOnlyDictionary<Guid, string>? sources = null)
    {
        var token = context.CancellationToken;
        var items = new List<(ProjectAsset Asset, double Duration)>();
        var silentVideos = new HashSet<Guid>();
        foreach (var item in media)
        {
            context.ReportProgress(new("Tasks.ReadMedia", items.Count, media.Length, item.Name));
            token.ThrowIfCancellationRequested();
            var info = await SourceMediaInfo.ReadAsync(file, item, token, sources?.GetValueOrDefault(item.Id));
            if (item.Kind == AssetKind.Video && !info.HasAudio)
            {
                silentVideos.Add(item.Id);
            }
            items.Add((item, info.Duration));
        }
        token.ThrowIfCancellationRequested();
        return SequenceEditor.PlaceMedia(file.Document, target, time, items, silentVideos, selection, mode);
    }

    private async Task ExtractAudioAsync(Guid id)
    {
        if (File is not { } file)
        {
            return;
        }
        var source = Document.Sequence.Tracks.Single(t => t.Clips.Any(c => c.Id == id));
        var video = source.Clips.Single(c => c.Id == id && c.Kind == ClipKind.Video);
        if (!video.IncludeAudio || TimelineProperties.IsLocked(Document.Sequence, source))
        {
            return;
        }
        var asset = Document.Assets.Single(a => a.Id == video.AssetId);
        var info = await Operations.RunAsync("Tasks.ReadMedia",
            context => MediaProbe.ReadAsync(AssetCatalog.Resolve(file, asset), context.CancellationToken), canCancel: true);
        if (file != File)
        {
            return;
        }
        if (!info.HasAudio)
        {
            throw new InvalidOperationException(UiLanguage.Get("SequenceNoAudio"));
        }
        var previous = Document.Sequence;
        var updated = TimelineEdit.DetachAudio(previous, video.Id);
        var track = updated.Tracks.Single(t => !previous.Tracks.Any(p => p.Id == t.Id));
        SequenceEditor.Commit(_ => updated);
        SequenceEditor.Select(new(track.Id, track.Clips.Single().Id));
    }

    private Task AddTransformAsync(Guid id)
    {
        var track = Document.Sequence.Tracks.Single(t => t.Id == id || t.Clips.Any(c => c.Id == id));
        var graph = Locate(TransformGraph.Create(Document));
        var instance = new EffectInstance(Guid.NewGuid(), graph.Id);
        var sequence = TimelineProperties.ChangeEffects(Document.Sequence, id, effects => [.. effects, instance]);
        Edit(Document with { Graphs = [.. Document.Graphs, graph], Sequence = sequence });
        SequenceEditor.Reveal(track);
        SequenceEditor.Select(new(track.Id, id == track.Id ? null : id, instance.Id));
        return Task.CompletedTask;
    }
}
