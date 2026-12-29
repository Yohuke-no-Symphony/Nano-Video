using Avalonia.Controls;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Source;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private SourcePreviewView sourceView = null!;

    internal SourcePreviewViewModel SourceMonitor => sourceView.Model;

    private void InitializeSource()
    {
        sourceView = new(new(host.DirectoryPath));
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
        assets.PreviewRequested += (asset, item) => _ = RunAsync(() => OpenSourceAsync(asset, item));
        Opened += SourceMonitor.Clear;
        Changed += RefreshSource;
        Persisted += SourceMonitor.Save;
        UiLanguage.Changed += RefreshSource;
        SequenceEditor.SelectionChanged += RefreshSourceTarget;
        Window.Closed += (_, _) =>
        {
            UiLanguage.Changed -= RefreshSource;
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
        else if (current != previous && File is { } file)
        {
            _ = SourceMonitor.OpenAsync(file, current, host.Settings.PreviewDecodeMode);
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

    private async Task ManageSubclipAsync(string action)
    {
        if (SourceMonitor.Selection is not { } selection || File is not { } file)
        {
            return;
        }
        var active = SourceMonitor.Active;
        if (action == "SourceRemove" && active is not null)
        {
            Edit(ProjectSubclips.Remove(Document, active.Id), action);
            return;
        }
        var creating = action == "SourceSaveRange";
        if (!creating && active is null)
        {
            return;
        }
        var suggested = creating ? UiLanguage.Format("SourceNewName", SourceMonitor.Subclips.Length + 1) :
            action == "SourceRename" ? active!.Name : $"{active!.Name} 2";
        var name = new TextBox { Text = suggested };
        var actions = Row();
        var dialog = Dialog(UiLanguage.Get(action), Column(name, Label(SourceMonitor.MarkText), actions), 380);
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
            file.Path != File?.Path || SourceMonitor.Selection != selection)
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
            SourceMonitor.Active = Document.Subclips.Single(item => item.Id == id);
        }
    }
}
