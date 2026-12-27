using Avalonia.Controls;
using Avalonia.Layout;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Timeline;
using VisualMusic.Desktop.Workbench;
using VisualMusic.Graph;
using static VisualMusic.Desktop.Studio.StudioUi;

namespace VisualMusic.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly Dictionary<Guid, (double Position, TimelineRange Range, ProjectHistory History)> timelineViews = [];
    private Guid playbackTimeline;
    private TimelineRange? restoreRange;
    private double AnimationStart => Document.Range.RestartAnimation ? 0 : Document.Range.Start;

    private void InitializeTimelineAssets()
    {
        Menu("File", "NewTimeline", () => NewTimelineAsync(null));
        Menu("File", "DuplicateTimeline", () => NewTimelineAsync(Document.TimelineId));
        Menu("Visual", "TimelineSettings", TimelineSettingsAsync);
        tracks.Tabs.Selected += id => _ = RunAsync(() => SwitchTimelineAsync(id));
        tracks.Tabs.Create += () => _ = RunAsync(() => NewTimelineAsync(null));
        tracks.Tabs.Duplicate += () => _ = RunAsync(() => NewTimelineAsync(Document.TimelineId));
        tracks.Tabs.Configure += () => _ = RunAsync(TimelineSettingsAsync);
        assets.Model.TimelineRequested += id => _ = RunAsync(() => SwitchTimelineAsync(id));
        assets.Model.GraphRequested += OpenSubgraph;
        assets.NewTimelineRequested += id => _ = RunAsync(() => NewTimelineAsync(id));
        assets.NewGraphRequested += () => _ = RunAsync(() => CreateGraphAsync(false));
        assets.InsertGraphRequested += id => _ = RunAsync(() =>
        {
            InsertSubgraph(id);
            return Task.CompletedTask;
        });
        assets.ToggleTrackRequested += id =>
        {
            var ids = Document.Assets.Where(a => TimelineFiles.IsTrack(Document, a)).Select(a => a.Id).ToHashSet();
            if (!ids.Remove(id))
            {
                ids.Add(id);
            }
            Edit(Document with { TrackIds = [.. ids] });
        };
        Opened += () =>
        {
            timelineViews.Clear();
            restoreRange = null;
            playbackTimeline = Guid.Empty;
        };
        Changed += () => tracks.Tabs.ShowProject(Document);
        InitializeAssetRefresh();
    }

    internal async Task SwitchTimelineAsync(Guid id)
    {
        if (File is null || !await CanDiscardCode())
        {
            return;
        }
        if (id == Document.TimelineId)
        {
            OpenMainGraph();
            return;
        }
        ActivateTimeline(TimelineFiles.Select(Document, id));
    }

    internal void ActivateTimeline(ProjectDocument next)
    {
        player.Stop();
        playbackTimer.Stop();
        loading?.Cancel();
        transport.Playing = false;
        timelineViews[Document.TimelineId] = (position, transport.Range, history);
        var previous = timelineViews.GetValueOrDefault(next.TimelineId);
        position = previous.Position;
        restoreRange = previous.Range;
        history = previous.History ?? new();
        history.Rebase(next);
        transport.Configure(next, 0, true);
        tracks.Clear();
        preview.Present(new(next.Width, next.Height), (_, _) => { });
        pipeline?.Dispose();
        pipeline = null;
        Apply(next with { Graph = next.Graph ?? NodeCatalog.Default() });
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
        var dialog = Dialog(original is null ? "新建时间轴" : "复制时间轴", Column(Label("时间轴名称"), name, actions), 375);
        var accept = Button("创建", () => dialog.Close(true), true);
        accept.IsDefault = true;
        actions.Children.AddRange([accept, Button("取消", () => dialog.Close(false))]);
        dialog.Opened += (_, _) =>
        {
            name.Focus();
            name.SelectAll();
        };
        if (await dialog.ShowDialog<bool>(Window))
        {
            var folder = assets.Model.InTimelines ? assets.Model.CurrentFolder : AssetFolders.TimelineRoot;
            var next = TimelineFiles.Create(Document, name.Text?.Trim() ?? "", copy, AssetFolders.RelativePath(Document, folder));
            ActivateTimeline(next);
            await SaveAsync();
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
            Label("画布与帧率"), Row(width, Label("×"), height, Label("像素"), fps, Label("fps")),
            Label(sourceLength > 0 ? UiLanguage.Format("MasterRangeLength", TimelineRange.Format(sourceLength)) :
                UiLanguage.Get("MasterRange")),
            Row(Label("入点"), start, Label("出点"), end, Button("整曲", () =>
            {
                start.Text = "0";
                end.Text = "";
            })), mode, error, actions), 510);
        actions.Children.Add(Button("确定", () =>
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
        actions.Children.Add(Button("取消", dialog.Close));
        await dialog.ShowDialog(Window);
    }
}
