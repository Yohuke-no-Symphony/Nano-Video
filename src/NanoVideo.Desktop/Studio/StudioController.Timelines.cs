using Avalonia.Controls;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly Dictionary<Guid, (double Position, TimelineRange Range, ProjectHistory History)> timelineViews = [];
    private Guid playbackTimeline;
    private TimelineRange? restoreRange;

    private void InitializeTimelineAssets()
    {
        Menu("Visual", "NewTimeline", () => NewTimelineAsync(null));
        Menu("Visual", "DuplicateTimeline", () => NewTimelineAsync(Document.TimelineId));
        Menu("Visual", "VariantCreate", () => CreateVariantAsync(Document.TimelineId));
        Menu("Visual", "VariantReview", ChooseVariantAsync);
        InitializeInheritance();
        Menu("Visual", "TimelineSettings", TimelineSettingsAsync);
        Menu("Visual", "InsertComposition", InsertCompositionAsync);
        Menu("Visual", "CompositionExtract", ExtractCompositionAsync);
        Menu("Visual", "ParentComposition", ParentCompositionAsync);
        InitializeSequenceEditor();
        SequenceEditor.EnterCompositionRequested += id => _ = RunAsync(() => EnterCompositionAsync(id));
        SequenceEditor.ReturnToCompositionRequested += id => _ = RunAsync(() => ReturnToCompositionAsync(id));
        assets.Model.TimelineRequested += id => _ = RunAsync(() => SwitchTimelineAsync(id));
        assets.NewTimelineRequested += id => _ = RunAsync(() => NewTimelineAsync(id));
        assets.InsertGraphRequested += id => _ = RunAsync(() =>
        {
            InsertSubgraph(id);
            return Task.CompletedTask;
        });
        Opened += () =>
        {
            timelineViews.Clear();
            SequenceEditor.SetAncestors([]);
            restoreRange = null;
            playbackTimeline = Guid.Empty;
        };
        InitializeAssetRefresh();
    }

    internal async Task<bool> SwitchTimelineAsync(Guid id, bool interactive = true)
    {
        if (File is null || Document.Timelines.All(item => item.Id != id))
        {
            return false;
        }
        if (id == Document.TimelineId)
        {
            return true;
        }
        if (interactive ? !await CanDiscardCode() : HasDraft)
        {
            return false;
        }
        await RefreshVariantsAsync();
        ActivateTimeline(TimelineFiles.Select(Document, id), switching: true);
        return Document.TimelineId == id;
    }

    internal void ActivateTimeline(ProjectDocument next, bool switching = false)
    {
        player.Stop();
        playbackTimer.Stop();
        CancelPreview();
        transport.Playing = false;
        if (next.TimelineId != Document.TimelineId)
        {
            SequenceEditor.SetAncestors([]);
        }
        timelineViews[Document.TimelineId] = (position, restoreRange ?? transport.Range, history);
        var previous = timelineViews.GetValueOrDefault(next.TimelineId);
        position = previous.Position;
        restoreRange = previous.Range;
        history = previous.History ?? new();
        history.Rebase(next);
        historyNeedsRebase = projectScope = false;
        transport.Configure(next, 0, true);
        tracks.Clear();
        preview.Present(new(next.Width, next.Height), (_, _) => { });
        pipeline?.Dispose();
        pipeline = null;
        Apply(next, switching: switching);
    }

    private async Task NewTimelineAsync(Guid? copy)
    {
        if (File is null)
        {
            await CreateAsync(true);
            if (File is null)
            {
                return;
            }
            copy = null;
        }
        if (!await CanDiscardCode())
        {
            return;
        }
        var original = Document.Timelines.FirstOrDefault(t => t.Id == copy);
        var index = Document.Timelines.Length + 1;
        while (Document.Timelines.Any(t => t.Name == UiLanguage.Format("NewTimelineName", index)))
        {
            index++;
        }
        var name = new TextBox
        {
            Text = original is null ? UiLanguage.Format("NewTimelineName", index) :
                UiLanguage.Format("CopyTimelineName", original.Name)
        };
        var actions = Row();
        var linked = new CheckBox
        {
            IsVisible = original is not null,
            Content = UiLanguage.Get("CompositionLinkCopy")
        };
        var dialog = Dialog(UiLanguage.Get(original is null ? "NewTimelineLabel" : "CopyTimeline"),
            Column(Label(UiLanguage.Get("TimelineName")), name, linked, actions), 375);
        var accept = Button(UiLanguage.Get("Create"), () => dialog.Close(true), true);
        accept.IsDefault = true;
        actions.Children.AddRange([accept, Button(UiLanguage.Get("Cancel"), () => dialog.Close(false))]);
        dialog.Opened += (_, _) =>
        {
            name.Focus();
            name.SelectAll();
        };
        if (await dialog.ShowDialog<bool>(Window))
        {
            var folder = assets.Model.CurrentFolder;
            var next = TimelineFiles.Create(Document, name.Text?.Trim() ?? "", copy,
                AssetFolders.RelativePath(Document, folder), linked.IsChecked == true);
            await CommitStructureAsync(next, original is null ? "NewTimeline" : "DuplicateTimeline");
            ActivateTimeline(TimelineFiles.Select(Document, next.TimelineId));
        }
    }

    private Task TimelineSettingsAsync()
    {
        if (File is not null && assets.Model.Find(Document.TimelineId) is { } row)
        {
            InspectProjectItems([row], true);
            if (MainInspector.Body.Content is ScrollViewer scroll)
            {
                scroll.ScrollToHome();
            }
        }
        return Task.CompletedTask;
    }

    private void InspectCurrentTimeline()
    {
        Section("Screen", UiLanguage.Resource("InspectorCanvas"),
            WorkbenchIcon.Button("Export", "VideoExport", () => _ = RunAsync(ExportAsync)));
        var project = ProjectId;
        var revision = Revision;
        var panel = properties;
        var view = new TimelineSettingsView();
        view.DataContext = new TimelineSettingsViewModel(Document, updated =>
        {
            if (closing || Operations.IsEditingRestricted || ProjectId != project || Revision != revision ||
                updated.TimelineId != Document.TimelineId || !panel.Children.Contains(view))
            {
                throw new InvalidOperationException(UiLanguage.Get("OpenProjectChanged"));
            }
            if (Document.Range != updated.Range)
            {
                position = 0;
            }
            // A save may rebuild the file index. Merge only fields edited in this panel into the current document.
            Edit(Document with
            {
                Width = updated.Width, Height = updated.Height, FrameRate = updated.FrameRate, Range = updated.Range
            }, null, timelineAction: "CurrentTimelineSettings");
        });
        panel.Children.Add(view);
        InspectTimelineBlackboard(panel);
    }

    private Button OpenTimelineEditor(Guid id)
    {
        var project = ProjectId;
        var open = Button(UiLanguage.Resource("TimelineOpenEdit"), () => _ = RunAsync(async () =>
        {
            if (ProjectId == project && await SwitchTimelineAsync(id) && ProjectId == project)
            {
                await TimelineSettingsAsync();
            }
        }));
        open.Name = "TimelineOpenEdit";
        return open;
    }
}
