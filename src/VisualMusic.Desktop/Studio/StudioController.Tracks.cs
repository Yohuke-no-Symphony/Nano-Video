using Avalonia.Controls;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Playback;
using VisualMusic.Desktop.Timeline;
using VisualMusic.Desktop.Workbench;
using VisualMusic.Graph;
using VisualMusic.Media;
using VisualMusic.Rendering.Effects;
using VisualMusic.Timeline;
using static VisualMusic.Desktop.Studio.StudioUi;

namespace VisualMusic.Desktop.Studio;

internal sealed partial class StudioController
{
    private TimelinePanel tracks = null!;
    private TimelineEditorViewModel SequenceEditor => transport.Editor;

    private void InitializeSequenceEditor()
    {
        SequenceEditor.Edited += Edit;
        SequenceEditor.SettingsRequested += () => _ = RunAsync(TimelineSettingsAsync);
        SequenceEditor.SelectionChanged += InspectSelection;
        SequenceEditor.OpenGraph += OpenGraphFile;
        SequenceEditor.PlaceRequested += (track, time, drop) => _ = RunAsync(() => PlaceAsync(track, time, drop));
        SequenceEditor.RenameRequested += id => _ = RunAsync(() => RenameTrackAsync(id));
        SequenceEditor.ExtractAudio += id => _ = RunAsync(() => ExtractAudioAsync(id));
        SequenceEditor.TransformEffectRequested += id => _ = RunAsync(() => AddTransformAsync(id));
        Opened += SequenceEditor.Reset;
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
        tracks.RefreshMedia();
    }

    private async Task RenameTrackAsync(Guid id)
    {
        var track = Document.Sequence.Tracks.Single(t => t.Id == id);
        var name = new TextBox { Text = track.Name };
        var actions = Row();
        var dialog = Dialog("重命名轨道", Column(name, actions), 355);
        var accept = Button("确定", () => dialog.Close(true), true);
        accept.IsDefault = true;
        actions.Children.AddRange([accept, Button("取消", () => dialog.Close(false))]);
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
        if (data.GraphId is { } graphId && SequenceEditor.Graph(graphId) is { } graph)
        {
            SequenceEditor.PlaceGraph(graph, target, time, data);
            return;
        }

        if (data.Paths.Any(path => !SequenceEditor.AcceptsMedia(target, AssetCatalog.Classify(path))))
        {
            return;
        }
        ProjectAsset[] media = data.Asset is { } asset ? [asset] : await ImportMediaAsync(data.Paths, false);
        if (File is not { } file || media.Length == 0)
        {
            return;
        }
        var items = new List<(ProjectAsset Asset, double Duration)>();
        foreach (var item in media)
        {
            if (!SequenceEditor.AcceptsMedia(target, item.Kind) || !file.Document.Assets.Contains(item))
            {
                return;
            }
            var path = AssetCatalog.Resolve(file, item);
            var duration = item.Kind switch
            {
                AssetKind.Image => 5,
                AssetKind.Midi when Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase) =>
                    await Task.Run(() => MarchScore.Load(path).DurationSeconds),
                AssetKind.Midi => (await MidiSource.LoadAsync(path)).DurationSeconds,
                _ => (await MediaProbe.ReadAsync(path)).DurationSeconds
            };
            if (duration <= 0 || !double.IsFinite(duration))
            {
                throw new InvalidDataException(UiLanguage.Translate("素材没有可用的时长"));
            }
            items.Add((item, duration));
        }
        if (File == file)
        {
            var next = SequenceEditor.PlaceMedia(Document, target, time, items);
            var existing = Document.Sequence.Tracks.SelectMany(t => t.Clips).Select(c => c.Id).ToHashSet();
            Edit(next);
            var track = next.Sequence.Tracks.First(t => t.Clips.Any(c => !existing.Contains(c.Id)));
            SequenceEditor.Select(new(track.Id, track.Clips.First(c => !existing.Contains(c.Id)).Id));
        }
    }

    private async Task ExtractAudioAsync(Guid id)
    {
        if (File is not { } file)
        {
            return;
        }
        var source = Document.Sequence.Tracks.Single(t => t.Clips.Any(c => c.Id == id));
        var video = source.Clips.Single(c => c.Id == id && c.Kind == ClipKind.Video);
        if (TimelineProperties.IsLocked(Document.Sequence, source))
        {
            return;
        }
        var asset = Document.Assets.Single(a => a.Id == video.AssetId);
        var info = await MediaProbe.ReadAsync(AssetCatalog.Resolve(file, asset));
        if (file != File)
        {
            return;
        }
        if (!info.HasAudio)
        {
            throw new InvalidOperationException(UiLanguage.Translate("视频没有音轨"));
        }
        var clip = new Clip(Guid.NewGuid(), video.Name, ClipKind.Audio, video.Start, video.Duration)
        {
            AssetId = asset.Id, SourceIn = video.SourceIn, Speed = video.Speed, SourceDuration = video.SourceDuration
        };
        var track = new Track(Guid.NewGuid(), video.Name, TrackKind.Audio)
        {
            ParentId = source.ParentId, Muted = true, Clips = [clip]
        };
        SequenceEditor.Commit(s => TimelineProperties.AddTrack(s, track));
        SequenceEditor.Select(new(track.Id, clip.Id));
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
