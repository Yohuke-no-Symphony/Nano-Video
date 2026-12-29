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
        SequenceEditor.SettingsRequested += () => _ = RunAsync(TimelineSettingsAsync);
        SequenceEditor.SelectionChanged += () =>
        {
            RefreshEffects();
            var selection = SequenceEditor.Selection;
            if (selection.EffectId.HasValue && (!selection.KeyTime.HasValue || editingEffectInput))
            {
                if (Window.Workbench.IsVisible(WorkbenchPanel.Effects))
                {
                    Window.Workbench.SelectInspector(WorkbenchPanel.Effects);
                }
                else
                {
                    Window.ShowPanel(WorkbenchPanel.Effects);
                }
            }
            else if (selection.KeyTime.HasValue || selection.MarkerId.HasValue || selection == default)
            {
                Window.Workbench.SelectInspector(WorkbenchPanel.Properties);
            }
            if (selectedNode.HasValue && SequenceEditor.Selection != default)
            {
                editor.ClearSelection();
            }
            else
            {
                InspectSelection();
            }
        };
        SequenceEditor.OpenGraph += id => OpenGraphFile(id, fromTimeline: true);
        SequenceEditor.PlaceRequested += (track, time, drop) => _ = RunAsync(() => PlaceAsync(track, time, drop));
        SequenceEditor.RenameRequested += id => _ = RunAsync(() => RenameTrackAsync(id));
        SequenceEditor.ExtractAudio += id => _ = RunAsync(() => ExtractAudioAsync(id));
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
        Changed += () =>
        {
            SequenceEditor.Show(Document);
            InspectSelection();
            RefreshEffects();
        };
        SequenceEditor.Show(Document);
        RefreshEffects();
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
        if (data.ResourceId is { } id && data.ClipId is { } clipId && target is { } trackId)
        {
            var selection = new TimelineSelection(trackId, clipId);
            if (SequenceEditor.HasSelection(selection) && Document.Resources.Any(resource => resource.Id == id))
            {
                SequenceEditor.Select(selection);
                assets.ApplyResource(id);
            }
            return;
        }
        if (data.GraphId is { } graphId && SequenceEditor.Graph(graphId) is { } graph)
        {
            SequenceEditor.PlaceGraph(graph, target, time, data);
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

        async Task<ProjectDocument> Prepare(ProjectFile file, ProjectAsset[] media, StudioTaskContext context)
        {
            var next = await PlaceMediaAsync(file, media, target, time, context, data.Source, data.Mode);
            var existing = file.Document.Sequence.Tracks.SelectMany(t => t.Clips).Select(c => c.Id).ToHashSet();
            selected = next.Sequence.Tracks.Where(track => target is null || target == track.Id).SelectMany(track => track.Clips
                .Where(clip => Math.Abs(clip.Start - time) < 1e-8 && !existing.Contains(clip.Id) && clip.AssetId == media[0].Id)
                .Select(clip => new TimelineSelection(track.Id, clip.Id))).First();
            return next;
        }
    }

    private async Task<ProjectDocument> PlaceMediaAsync(ProjectFile file, ProjectAsset[] media, Guid? target, double time,
        StudioTaskContext context, SourceSelection? selection = null, SourcePlacement mode = SourcePlacement.Place)
    {
        var token = context.CancellationToken;
        var items = new List<(ProjectAsset Asset, double Duration)>();
        var silentVideos = new HashSet<Guid>();
        foreach (var item in media)
        {
            context.ReportProgress(new("Tasks.ReadMedia", items.Count, media.Length, item.Name));
            token.ThrowIfCancellationRequested();
            var path = AssetCatalog.Resolve(file, item);
            var info = item.Kind is AssetKind.Video or AssetKind.Audio ? await MediaProbe.ReadAsync(path, token) : null;
            if (item.Kind == AssetKind.Video && !info!.HasAudio)
            {
                silentVideos.Add(item.Id);
            }
            var duration = item.Kind switch
            {
                AssetKind.Image => 5,
                AssetKind.Midi when Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase) =>
                    await Task.Run(() => EventScore.Load(path).DurationSeconds, token),
                AssetKind.Midi => (await MidiSource.LoadAsync(path, token: token)).DurationSeconds,
                _ => info!.DurationSeconds
            };
            if (duration <= 0 || !double.IsFinite(duration))
            {
                throw new InvalidDataException(UiLanguage.Get("SequenceInvalidMedia"));
            }
            items.Add((item, duration));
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
