using Avalonia.Controls;
using Avalonia.Layout;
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
            compositionPath.Clear();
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
        timelineViews[Document.TimelineId] = (position, transport.Range, history);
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

    private async Task TimelineSettingsAsync()
    {
        if (File is null)
        {
            return;
        }
        var clip = Document.Range;
        var sourceLength = pipeline?.SourceDuration ?? 0;
        var start = new TextBox { Text = clip.Start.ToString("0.######"), Width = 104 };
        var end = new TextBox { Text = clip.End?.ToString("0.######"), PlaceholderText = UiLanguage.Get("TrackEnd"), Width = 104 };
        var mode = new ComboBox
        {
            ItemsSource = new[] { UiLanguage.Get("ExcerptProgress"), UiLanguage.Get("RestartProgress") },
            SelectedIndex = clip.RestartAnimation ? 1 : 0, HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var width = new TextBox { Text = Document.Width.ToString(), Width = 88 };
        var height = new TextBox { Text = Document.Height.ToString(), Width = 88 };
        var rate = Document.FrameRate;
        var fps = new TextBox { Width = 110, Text = rate.Denominator == 1 ? $"{rate.Numerator}" : $"{rate.Numerator}/{rate.Denominator}" };
        var actions = Row();
        var error = Label("", 12);
        error.IsVisible = false;
        var dialog = Dialog(UiLanguage.Format("TimelineTitle", Document.TimelineName), Column(
            Label(UiLanguage.Get("CanvasRate")), Row(width, Label("×"), height, Label(UiLanguage.Get("Pixels")), fps, Label("fps")),
            Label(sourceLength > 0 ? UiLanguage.Format("MasterRangeLength", TimelineRange.Format(sourceLength)) :
                UiLanguage.Get("MasterRange")),
            Row(Label(UiLanguage.Get("InPoint")), start, Label(UiLanguage.Get("OutPoint")), end, Button(UiLanguage.Get("FullTrack"), () =>
            {
                start.Text = "0";
                end.Text = "";
            })), mode, error, actions), 510);
        actions.Children.Add(Button(UiLanguage.Get("Ok"), () =>
        {
            var parts = fps.Text?.Split('/') ?? [];
            var denominator = 1;
            var finish = 0d;
            if (!int.TryParse(width.Text, out var w) || !int.TryParse(height.Text, out var h) || w <= 0 || h <= 0 ||
                w % 2 != 0 || h % 2 != 0 || parts.Length is < 1 or > 2 || !int.TryParse(parts[0], out var numerator) ||
                numerator <= 0 || parts.Length == 2 && (!int.TryParse(parts[1], out denominator) || denominator <= 0) ||
                !double.TryParse(start.Text, out var begin) || !double.IsFinite(begin) || begin < 0 ||
                !string.IsNullOrWhiteSpace(end.Text) && (!double.TryParse(end.Text, out finish) || !double.IsFinite(finish) || finish <= begin) ||
                sourceLength > 0 && (begin >= sourceLength || finish > sourceLength + 1e-6))
            {
                error.Text = UiLanguage.Get("InvalidTimeline");
                error.IsVisible = true;
                return;
            }
            position = 0;
            Edit(Document with
            {
                Width = w, Height = h, FrameRate = new(numerator, denominator),
                Range = new(begin, finish == 0 ? null : finish, mode.SelectedIndex == 1)
            });
            dialog.Close();
        }, true));
        actions.Children.Add(Button(UiLanguage.Get("Cancel"), dialog.Close));
        await dialog.ShowDialog(Window);
    }
}
