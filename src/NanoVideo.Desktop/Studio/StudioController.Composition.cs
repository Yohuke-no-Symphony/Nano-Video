using Avalonia.Controls;
using Avalonia.Layout;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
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

    private WrapPanel CompositionActions(Track track, Clip? clip = null)
    {
        var host = properties;
        var target = clip?.Id ?? track.Id;
        var expose = Button(UiLanguage.Resource("CompositionExpose"), () => _ = RunAsync(() => ExposeCompositionAsync(target, host)));
        expose.Name = "CompositionExpose";
        var actions = new WrapPanel { Children = { expose } };
        if (clip is null ? SequenceEditor.CanExtractTrack(track) : clip.Kind != ClipKind.Midi)
        {
            actions.Children.Add(CompositionExtractButton(track.Id, clip?.Id));
        }
        return actions;
    }

    private void InspectComposition(Track track, Clip clip)
    {
        var actions = CompositionActions(track, clip);
        if (!clip.HasPicture)
        {
            properties.Children.Add(actions);
            return;
        }
        void Update(Func<Clip, Clip> apply) =>
            SequenceEditor.Commit(s => TimelineProperties.ChangeClip(s, clip.Id, apply));

        if (clip.CompositionId is { } id && Document.Timelines.FirstOrDefault(t => t.Id == id) is { } child)
        {
            Section("Layers", child.Name);
            properties.Children.Add(new WrapPanel
            {
                Children =
                {
                    Button(UiLanguage.Resource("CompositionOpen"), () => _ = RunAsync(() => EnterCompositionAsync(id))),
                    Button(UiLanguage.Resource("CompositionDetach"), () => _ = RunAsync(() => DetachCompositionAsync(clip.Id)))
                }
            });
            InspectInstanceFields(clip, child);
            if (clip.TextOverrides.Count + clip.ImageOverrides.Count + clip.PropertyOverrides.Length > 0)
            {
                properties.Children.Add(Button(UiLanguage.Resource("CompositionReset"), () => Update(c => c with
                {
                    TextOverrides = [], ImageOverrides = [], PropertyOverrides = []
                })));
            }
        }
        properties.Children.Add(actions);
        var hasLinks = clip.AnimationLink.HasValue || clip.EffectsLink.HasValue || clip.StyleLink.HasValue;
        if (hasLinks || Document.Timelines.Length > 1 || track.Clips.Length > 1 || Document.Sequence.Tracks.Length > 1)
        {
            properties.Children.Add(Button(UiLanguage.Resource(hasLinks ? "CompositionLinks" : "CompositionLinkProperties"), () => _ = RunAsync(() => LinkClipAsync(clip))));
        }
    }

    private Button CompositionExtractButton(Guid trackId, Guid? clipId = null)
    {
        var button = Button(UiLanguage.Resource("CompositionExtract"), () =>
            SequenceEditor.ExtractComposition(trackId, clipId is { } id ? [id] : []));
        button.Name = "CompositionExtract";
        return button;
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
