using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Source;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private SourcePreviewView sourceView = null!;

    internal SourcePreviewViewModel SourceMonitor => sourceView.Model;
    internal Flyout? SubclipFlyout { get; private set; }

    private void InitializeSource()
    {
        sourceView = new(new(host.DirectoryPath));
        SourceMonitor.Quality = transport.Quality;
        transport.QualityChanged += () => SourceMonitor.Quality = transport.Quality;
        Window.SetPanel(WorkbenchPanel.Source, sourceView);
        SourceMonitor.Starting += () =>
        {
            if (player.IsPlaying)
            {
                player.Pause();
                playbackTimer.Stop();
                transport.Playing = false;
                UpdatePosition(player.PositionSeconds - Document.Range.Start);
            }
        };
        sourceView.PlacementRequested += mode => _ = RunAsync(() => PlaceSourceAsync(mode));
        sourceView.SubclipRequested += action => _ = RunAsync(() => ManageSubclipAsync(action));
        sourceView.BrowseRequested += anchor =>
        {
            if (SourceMonitor.Asset is { } asset)
            {
                ShowSubclips(asset, anchor, false);
            }
        };
        assets.PreviewRequested += (asset, item) => _ = RunAsync(() => OpenSourceAsync(asset, item));
        assets.SubclipsRequested += asset =>
            Dispatcher.UIThread.Post(() => ShowSubclips(asset, assets.Tree, true), DispatcherPriority.Input);
        Opened += () => SubclipFlyout?.Hide();
        Opened += SourceMonitor.Clear;
        Changed += RefreshSource;
        Persisted += SourceMonitor.Save;
        UiLanguage.Changed += RefreshSource;
        SequenceEditor.SelectionChanged += RefreshSourceTarget;
        Window.Closed += (_, _) =>
        {
            UiLanguage.Changed -= RefreshSource;
            SubclipFlyout?.Hide();
            sourceView.Dispose();
        };
    }

    internal async Task OpenSourceAsync(ProjectAsset asset, NamedSubclip? range = null)
    {
        if (File is not { } file || !file.Document.Assets.Contains(asset))
        {
            return;
        }
        Window.ShowPanel(WorkbenchPanel.Source);
        sourceView.RequestFocus();
        RefreshSourceTarget();
        await SourceMonitor.OpenAsync(file, asset, host.Settings.PreviewDecodeMode, range);
    }

    private void RefreshSource()
    {
        RefreshSourceTarget();
        if (SourceMonitor.Asset is not { } previous)
        {
            return;
        }
        var current = Document.Assets.FirstOrDefault(item => item.Id == previous.Id);
        if (current is null)
        {
            SourceMonitor.Clear();
        }
        else if (File is { } file && (current != previous || SourceMonitor.MediaChanged(file, current)))
        {
            var id = (SourceMonitor.Unavailable ?? SourceMonitor.Active)?.Id;
            var selected = Document.Subclips.FirstOrDefault(item => item.Id == id && item.Selection.AssetId == current.Id);
            _ = SourceMonitor.OpenAsync(file, current, host.Settings.PreviewDecodeMode, selected);
        }
        else
        {
            SourceMonitor.UpdateSubclips(Document);
        }
    }

    private void RefreshSourceTarget()
    {
        var target = Document.Sequence.Tracks.FirstOrDefault(item => item.Id == SequenceEditor.Selection.TrackId);
        SourceMonitor.CanInsert = target is { Kind: TrackKind.Standard } && !TimelineProperties.IsLocked(Document.Sequence, target);
        SourceMonitor.Target = target?.Kind != TrackKind.Standard ? UiLanguage.Get("SourcePickTrack") :
            SourceMonitor.CanInsert ? UiLanguage.Format("SourceTarget", target.Name) : UiLanguage.Get("SourceTargetLocked");
    }

    internal async Task PlaceSourceAsync(SourcePlacement mode)
    {
        if (SourceMonitor.Asset is not { } asset || SourceMonitor.Selection is not { } range)
        {
            return;
        }
        var target = mode == SourcePlacement.Place ? null : SequenceEditor.Selection.TrackId;
        if (mode != SourcePlacement.Place && !SourceMonitor.CanInsert)
        {
            throw new InvalidOperationException(SourceMonitor.Target);
        }
        SourceMonitor.Pause();
        await PlaceAsync(target, SequenceEditor.Now, new([asset], null, [], Source: range, Mode: mode));
        if (!Window.Workbench.IsFloating(WorkbenchPanel.Source))
        {
            Window.ShowPanel(WorkbenchPanel.Preview);
        }
    }

    internal NamedSubclip SaveSubclip(string name)
    {
        var selection = SourceMonitor.Selection ?? throw new InvalidOperationException(UiLanguage.Get("SourceRangeInvalid"));
        var item = new NamedSubclip(Guid.NewGuid(), name, selection);
        var next = ProjectSubclips.Add(Document, item);
        Edit(next, "SourceSaveRange");
        var savedItem = next.Subclips.Single(s => s.Id == item.Id);
        SourceMonitor.Active = savedItem;
        return savedItem;
    }

    private void ShowSubclips(ProjectAsset asset, Control anchor, bool pointer)
    {
        if (File is not { } file || !Document.Assets.Contains(asset) ||
            !Document.Subclips.Any(item => item.Selection.AssetId == asset.Id))
        {
            return;
        }
        SubclipFlyout?.Hide();
        var source = SourceMonitor.Player?.Asset == asset ? SourceMonitor.Player : null;
        var preferred = (SourceMonitor.Unavailable ?? SourceMonitor.Active)?.Id;
        var missing = !System.IO.File.Exists(AssetCatalog.Resolve(file, asset));
        var browser = new SubclipBrowser(new(asset, Document.Subclips, preferred, source?.DurationSeconds,
            source?.HasAudio, missing));
        var flyout = new Flyout
        {
            Content = browser,
            Placement = pointer ? PlacementMode.Pointer : PlacementMode.BottomEdgeAlignedLeft,
            FlyoutPresenterClasses = { "workbench-menu" }
        };
        browser.Requested += (action, item) =>
        {
            flyout.Hide();
            if (action == "Close" || file.Path != File?.Path || !Document.Assets.Contains(asset) ||
                item is not null && !Document.Subclips.Contains(item))
            {
                return;
            }
            if (action == "Original")
            {
                _ = RunAsync(async () =>
                {
                    await OpenSourceAsync(asset);
                    if (SourceMonitor.Asset == asset)
                    {
                        SourceMonitor.ClearMarks();
                    }
                });
            }
            else if (action == "ProjectPreview")
            {
                _ = RunAsync(() => OpenSourceAsync(asset, item));
            }
            else if (item is not null)
            {
                _ = RunAsync(() => ManageSubclipAsync(action, item));
            }
        };
        flyout.Opened += (_, _) => browser.BeginSearch();
        flyout.Closed += (_, _) =>
        {
            if (SubclipFlyout == flyout)
            {
                SubclipFlyout = null;
            }
        };
        SubclipFlyout = flyout;
        flyout.ShowAt(anchor, pointer);
    }

    private async Task ManageSubclipAsync(string action, NamedSubclip? requested = null)
    {
        var creating = action == "SourceSaveRange";
        var active = requested ?? SourceMonitor.Active;
        var selection = creating ? SourceMonitor.Selection : active?.Selection;
        if (File is not { } file || selection is null || !creating && (active is null || !Document.Subclips.Contains(active)))
        {
            return;
        }
        if (action == "SourceRemove" && active is not null)
        {
            Edit(ProjectSubclips.Remove(Document, active.Id), action);
            return;
        }
        var suggested = creating ? UiLanguage.Format("SourceNewName", SourceMonitor.Subclips.Length + 1) :
            action == "SourceRename" ? active!.Name : $"{active!.Name} 2";
        var name = new TextBox { Text = suggested };
        var actions = Row();
        var audio = Document.Assets.First(a => a.Id == selection.AssetId).Kind == AssetKind.Audio;
        string Time(double seconds) => TimelineRange.Format(seconds, microseconds: audio);
        var range = UiLanguage.Format("SourceRange", Time(selection.In), Time(selection.Out), Time(selection.Duration));
        var dialog = Dialog(UiLanguage.Get(action), Column(name, Label(range), actions), 380);
        var accept = Button(UiLanguage.Resource("Ok"), () => dialog.Close(true), true);
        accept.IsDefault = true;
        name.TextChanged += (_, _) => accept.IsEnabled = !string.IsNullOrWhiteSpace(name.Text);
        actions.Children.AddRange([accept, Button(UiLanguage.Resource("Cancel"), () => dialog.Close(false))]);
        dialog.Opened += (_, _) =>
        {
            name.Focus();
            name.SelectAll();
        };
        if (!await dialog.ShowDialog<bool>(Window) || name.Text?.Trim() is not { Length: > 0 } value ||
            file.Path != File?.Path || (creating ? SourceMonitor.Selection != selection : !Document.Subclips.Contains(active!)))
        {
            return;
        }
        if (creating)
        {
            SaveSubclip(value);
        }
        else if (action == "SourceRename")
        {
            Edit(ProjectSubclips.Rename(Document, active!.Id, value), action);
        }
        else
        {
            var id = Guid.NewGuid();
            Edit(ProjectSubclips.Duplicate(Document, active!.Id, id, value), action);
            if (SourceMonitor.Active?.Id == active.Id && SourceMonitor.Selection == active.Selection)
            {
                SourceMonitor.Active = Document.Subclips.Single(item => item.Id == id);
            }
        }
    }
}
