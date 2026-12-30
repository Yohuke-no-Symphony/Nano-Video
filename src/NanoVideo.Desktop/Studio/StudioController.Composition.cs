using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly Stack<(Guid Parent, Guid Child)> compositionPath = [];

    private async Task InsertCompositionAsync()
    {
        if (File is null)
        {
            return;
        }
        var choices = CompositionGraph.Candidates(Document);
        if (choices.Length == 0)
        {
            throw new InvalidOperationException(UiLanguage.Get("CompositionCreateFirst"));
        }
        var picker = new ComboBox
        {
            ItemsSource = choices.Select(t => t.Name).ToArray(),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            SelectedIndex = 0
        };
        var actions = Row();
        var dialog = Dialog(UiLanguage.Get("InsertComposition"), Column(picker, actions), 375);
        actions.Children.Add(Button(UiLanguage.Resource("CompositionInsert"), () => dialog.Close(true), true));
        actions.Children.Add(Button(UiLanguage.Resource("Cancel"), () => dialog.Close(false)));
        if (await dialog.ShowDialog<bool>(Window) && picker.SelectedIndex >= 0)
        {
            var track = Document.Sequence.Tracks.FirstOrDefault(t => t.Id == SequenceEditor.Selection.TrackId);
            SequenceEditor.PlaceComposition(choices[picker.SelectedIndex], track, SequenceEditor.Now);
        }
    }

    private async Task EnterCompositionAsync(Guid id)
    {
        var parent = Document.TimelineId;
        await SwitchTimelineAsync(id);
        if (Document.TimelineId == id)
        {
            compositionPath.Push((parent, id));
        }
    }

    private async Task ParentCompositionAsync()
    {
        if (compositionPath.TryPeek(out var top) && top.Child == Document.TimelineId &&
            Document.Timelines.Any(t => t.Id == top.Parent))
        {
            await SwitchTimelineAsync(top.Parent);
            if (Document.TimelineId == top.Parent)
            {
                compositionPath.Pop();
            }
            return;
        }
        var parent = Document.Timelines.FirstOrDefault(t => t.Sequence.Tracks.SelectMany(track => track.Clips)
            .Any(c => c.CompositionId == Document.TimelineId));
        if (parent is not null)
        {
            await SwitchTimelineAsync(parent.Id);
        }
    }

    private void CompositionActions(InspectorHeader header, Track track, Clip? clip)
    {
        var host = properties;
        var target = clip?.Id ?? track.Id;
        var locked = TimelineProperties.IsLocked(Document.Sequence, track);
        foreach (var field in host.GetLogicalDescendants().OfType<InspectorRow>())
        {
            var expose = WorkbenchMenu.Item("Link", UiLanguage.Get("CompositionExpose"),
                () => _ = RunAsync(() => ExposeCompositionAsync(target, host)), !locked);
            expose.Name = "CompositionExpose";
            field.ContextMenu ??= new();
            field.ContextMenu.Items.Add(expose);
        }
        if (clip is { HasPicture: true, CompositionId: { } id } && Document.Timelines.Any(t => t.Id == id))
        {
            AddInspectorMenu(header, "Open", "CompositionOpen", () => _ = RunAsync(() => EnterCompositionAsync(id)), !locked);
            AddInspectorMenu(header, "Copy", "CompositionDetach", () => _ = RunAsync(() => DetachCompositionAsync(clip.Id)), !locked);
            var pin = buildingInspector;
            var advanced = instanceFields.TryGetValue(host, out var path) && path.InstancePath.FirstOrDefault() == clip.Id;
            AddInspectorMenu(header, "Properties", advanced ? "CompositionParameters" : "CompositionFields",
                () => ShowInstanceFields(clip, pin, advanced ? null : new(new(Guid.Empty, ""))), !locked);
            if (clip.TextOverrides.Count + clip.ImageOverrides.Count + clip.PropertyOverrides.Length > 0)
            {
                AddInspectorMenu(header, "Refresh", "CompositionReset", () => SequenceEditor.Commit(sequence =>
                    TimelineProperties.ChangeClip(sequence, clip.Id, current => current with
                    {
                        TextOverrides = [], ImageOverrides = [], PropertyOverrides = []
                    })), !locked);
            }
        }
        if (clip is null ? SequenceEditor.CanExtractTrack(track) : clip.Kind != ClipKind.Midi)
        {
            AddInspectorMenu(header, "Layers", "CompositionExtract", () =>
                SequenceEditor.ExtractComposition(track.Id, clip is null ? [] : [clip.Id]), !locked);
        }
        if (clip is { HasPicture: true })
        {
            AddInspectorMenu(header, "Effect", "LayerEffectExtract", () => SequenceEditor.ExtractLayerEffect(clip.Id),
                !locked && TimelineEditorViewModel.CanExtractLayerEffect(clip));
            var linked = clip.AnimationLink.HasValue || clip.EffectsLink.HasValue || clip.StyleLink.HasValue;
            if (linked || Document.Timelines.Length > 1 || track.Clips.Length > 1 || Document.Sequence.Tracks.Length > 1)
            {
                AddInspectorMenu(header, "Link", linked ? "CompositionLinks" : "CompositionLinkProperties",
                    () => _ = RunAsync(() => LinkClipAsync(clip)), !locked);
            }
        }
    }

    private async Task LinkClipAsync(Clip target)
    {
        var items = TimelineFiles.Capture(Document).Timelines.SelectMany(t =>
            t.Sequence.Tracks.SelectMany(track => track.Clips)
                .Where(c => c.Id != target.Id && c.Kind == target.Kind)
                .Select(c => (Name: $"{t.Name} / {c.Name}  ·  {c.Start:0.##} s", Clip: c))).ToArray();
        var links = Enum.GetValues<ClipLinkKind>();
        var labels = new[] { UiLanguage.Get("CompositionStyle"), UiLanguage.Get("CompositionAnimation"), UiLanguage.Get("SequenceEffects") };
        var source = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var kind = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = links.Select((item, i) => labels[i] +
                (ClipLinks.Id(target, item).HasValue ? " · " + UiLanguage.Get("CompositionLinked") : "")).ToArray(),
            SelectedIndex = 0
        };
        var actions = Row();
        var dialog = Dialog(UiLanguage.Get("CompositionLinkProperties"), Column(kind, source, actions), 430);
        var connect = Button(UiLanguage.Resource("CompositionLink"), () => dialog.Close(1), true);
        var disconnect = Button(UiLanguage.Resource("CompositionUnlink"), () => dialog.Close(2));
        void RefreshLinks()
        {
            if (kind.SelectedIndex < 0)
            {
                return;
            }
            var selected = links[kind.SelectedIndex];
            var group = ClipLinks.Id(target, selected);
            source.ItemsSource = items.Select(item => item.Name).ToArray();
            var match = group is null ? -1 : Array.FindIndex(items, item => ClipLinks.Id(item.Clip, selected) == group);
            source.SelectedIndex = items.Length > 0 ? Math.Max(0, match) : -1;
            connect.IsEnabled = items.Length > 0;
            disconnect.IsEnabled = group.HasValue;
        }
        kind.SelectionChanged += (_, _) => RefreshLinks();
        RefreshLinks();
        actions.Children.AddRange([connect, disconnect, Button(UiLanguage.Resource("Cancel"), () => dialog.Close(0))]);
        var action = await dialog.ShowDialog<int>(Window);
        if (action == 1 && source.SelectedIndex >= 0)
        {
            Edit(ClipLinks.Connect(Document, target.Id, items[source.SelectedIndex].Clip.Id, links[kind.SelectedIndex]));
        }
        else if (action == 2)
        {
            Edit(ClipLinks.Disconnect(Document, target.Id, links[kind.SelectedIndex]));
        }
    }
}
