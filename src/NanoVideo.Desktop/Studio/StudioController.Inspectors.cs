using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly List<PinnedInspector> pinnedInspectors = [];
    private PinnedInspector? buildingInspector;
    private readonly HashSet<(Guid Id, string Slot)> collapsedCards = [];
    private Guid? focusedEffect;
    private (TimelineSelection Selection, long Revision, long Generation)? displayedHost;
    private Guid[] inspectedAssets = [];
    private string inspectedTitle = "";
    private bool inspectorsReady;

    private void InitializeInspectors()
    {
        inspectorsReady = true;
        ConnectInspector(MainInspector, null);
        Window.Workbench.InspectorLayoutChanged += InspectSelection;
        Window.Workbench.InspectorClosed += tool => pinnedInspectors.RemoveAll(pin => pin.Tool == tool);
        assets.InspectionRequested += rows => InspectProjectItems(rows, false);
        Opened += () =>
        {
            inspectedAssets = [];
            collapsedCards.Clear();
            focusedEffect = null;
            foreach (var pin in pinnedInspectors.ToArray())
            {
                Window.Workbench.CloseInspector(pin.Tool);
            }
        };
        Changed += RefreshPinnedInspectors;
        UiLanguage.Changed += RefreshInspectorLanguage;
        Window.Closed += (_, _) => UiLanguage.Changed -= RefreshInspectorLanguage;
        InspectSelection();
    }

    private void RefreshInspectorLanguage()
    {
        // The selected host keeps its controls across repeated selections, including localized picker choices.
        if (selectedNode is null && SequenceEditor.Selection != default)
        {
            InspectSelection();
        }
        RefreshStyles();
        RefreshPinnedInspectors();
    }

    private void FollowTimelineSelection(TimelineSelection selection)
    {
        inspectedAssets = [];
        if (selection.EffectId is { } id && (!selection.KeyTime.HasValue || editingEffectInput))
        {
            focusedEffect = id;
            collapsedCards.Remove((id, "Effect"));
        }
        else
        {
            focusedEffect = null;
        }
        if (focusedEffect.HasValue && !Window.Workbench.IsVisible(WorkbenchPanel.Properties))
        {
            Window.Workbench.Show(WorkbenchPanel.Properties);
        }
        else
        {
            var text = !selection.EffectId.HasValue && selection.Property is null &&
                selection.ClipId.HasValue && SequenceEditor.SelectedKeys.Count <= 1 &&
                textSelection.Clips.Length > 0 && textSelection.Clips.Length == SequenceEditor.SelectedClips.Count;
            Window.Workbench.SelectInspector(text && Window.Workbench.IsVisible(WorkbenchPanel.Styles)
                ? WorkbenchPanel.Styles : WorkbenchPanel.Properties);
        }
    }

    private void InspectSharedResource(ProjectResource resource, bool activate = true)
    {
        if (assets.Model.Find(resource.Id) is { } row)
        {
            InspectProjectItems([row], activate);
        }
    }

    private void InspectProjectItems(AssetTreeRow[] rows, bool activate)
    {
        if (rows.Length == 0 && assets.Model.CurrentDirectory is { } folder)
        {
            rows = [folder];
        }
        inspectedAssets = rows.Select(item => item.Id).ToArray();
        if (rows.Length != 0 && selectedNode.HasValue)
        {
            // The project file takes over the inspector. Clicking the same node again must reissue the selection event.
            editor.ClearSelection();
        }
        inspectedTitle = rows.Length == 1 ? rows[0].DisplayName : UiLanguage.Format("ProjectSelectionCount", rows.Length);
        var next = rows is [{ Resource: { Missing: false, Extension: ".nvstyle" } resource }] ? resource.Id : (Guid?)null;
        if (editingStyle != next)
        {
            editingStyle = next;
            RefreshStyles();
        }
        InspectSelection();
        if (activate)
        {
            Window.ShowPanel(WorkbenchPanel.Properties);
        }
        else
        {
            Window.Workbench.SelectInspector(WorkbenchPanel.Properties);
        }
    }

    private void InspectTimelineSelection(TimelineSelection selection)
    {
        if (displayedHost is { } current && current.Revision == projectRevision && current.Generation == trust.Generation &&
            (current.Selection == selection || selection.ClipId is null && current.Selection with { EffectId = selection.EffectId } == selection) &&
            !textSelection.Local &&
            SequenceEditor.SelectedClips.Count <= 1 && SequenceEditor.SelectedKeys.Count == 0)
        {
            if (current.Selection != selection)
            {
                mainProperties.Children[0] = SelectionHeader(selection, null);
                displayedHost = (selection, projectRevision, trust.Generation);
            }
            RevealFocusedEffect();
            return;
        }
        InspectSelection();
    }

    private void InspectSelection()
    {
        displayedHost = null;
        if (!inspectorsReady)
        {
            InspectPrimaryProperties();
            return;
        }
        if (!Window.Workbench.IsVisible(WorkbenchPanel.Properties))
        {
            mainProperties.Children.Clear();
            return;
        }
        if (inspectedAssets.Length > 1)
        {
            InspectMultipleAssets();
            return;
        }
        if (inspectedAssets is [var resource])
        {
            BuildSharedInspector(resource, null);
            return;
        }
        if (!selectedNode.HasValue && SequenceEditor.Document == Document && MultipleSelectionHeader() is { } header)
        {
            mainProperties.Children.Clear();
            mainProperties.Children.Add(header);
            if (SequenceEditor.SelectedClips.Count > 1 && textSelection.Clips.Length == SequenceEditor.SelectedClips.Count &&
                SequenceEditor.SelectedKeys.Count <= 1 && !Window.Workbench.IsVisible(WorkbenchPanel.Styles))
            {
                var typography = WorkbenchTemplates.FieldGroup();
                BuildStyles(null, typography, null);
                mainProperties.Children.Add(typography);
            }
            return;
        }
        if (selectedNode.HasValue || SequenceEditor.Selection == default || SequenceEditor.Document != Document)
        {
            InspectPrimaryProperties();
            if (!selectedNode.HasValue)
            {
                var timelineHeader = new InspectorHeader("Timeline", Document.TimelineName, Document.Name, asset: true);
                if (File is not null)
                {
                    AddPinActions(timelineHeader, Document.TimelineName, default, Document.TimelineId, null);
                }
                mainProperties.Children.Insert(0, timelineHeader);
            }
            return;
        }
        var selection = SequenceEditor.Selection;
        InspectPrimaryProperties();
        mainProperties.Children.Insert(0, SelectionHeader(selection, null));
        if (selection.TrackId.HasValue && selection.Property is null && !selection.KeyTime.HasValue &&
            !selection.TransitionId.HasValue && !selection.MarkerId.HasValue)
        {
            displayedHost = (selection, projectRevision, trust.Generation);
        }
        RevealFocusedEffect();
    }

    private void RevealFocusedEffect()
    {
        if (focusedEffect is { } id)
        {
            focusedEffect = null;
            RevealCard(mainProperties, id);
        }
    }

    private InspectorHeader? MultipleSelectionHeader()
    {
        if (SequenceEditor.SelectedKeys.Count > 1)
        {
            return new InspectorHeader("Keyframe", UiLanguage.Format("InspectorSelectedKeys", SequenceEditor.SelectedKeys.Count), "");
        }
        return SequenceEditor.SelectedClips.Count > 1
            ? new InspectorHeader("Layers", UiLanguage.Format("InspectorSelectedClips", SequenceEditor.SelectedClips.Count), "")
            : null;
    }

    private InspectorHeader SelectionHeader(TimelineSelection selection, PinnedInspector? pin)
    {
        var track = Document.Sequence.Tracks.FirstOrDefault(t => t.Id == selection.TrackId);
        var clip = track?.Clips.FirstOrDefault(c => c.Id == selection.ClipId);
        var marker = Document.Sequence.Markers.FirstOrDefault(m => m.Id == selection.MarkerId);
        var title = clip?.Name ?? track?.Name ?? marker?.Name ?? Document.TimelineName;
        if (clip?.Text is { } text && !string.IsNullOrWhiteSpace(text.Content))
        {
            using var lines = new StringReader(text.Content.Trim());
            title = lines.ReadLine() ?? title;
        }
        var source = Document.Timelines.FirstOrDefault(t => t.Id == clip?.CompositionId)?.Name ??
            Document.Assets.FirstOrDefault(a => a.Id == clip?.AssetId)?.Name ??
            Document.Resources.FirstOrDefault(r => r.Id == clip?.Text?.StyleId)?.Name;
        if (selection.EffectId is { } id && track is not null && InspectorEffects(track, clip).FirstOrDefault(e => e.Id == id) is { } effect)
        {
            source = SequenceEditor.EffectTitle(effect);
        }
        var path = string.Join("  /  ", new[] { Document.TimelineName, clip is null ? null : track?.Name, source }
            .Where(part => !string.IsNullOrWhiteSpace(part)));
        var icon = clip?.Kind switch
        {
            _ when selection.EffectId.HasValue => "Effect",
            ClipKind.Text => "TextLayer",
            ClipKind.Shape => "ShapeLayer",
            ClipKind.Composition => "Scenes",
            ClipKind.Adjustment => "AdjustmentLayer",
            null => marker is null ? "Layers" : "Marker",
            _ => clip.Kind.ToString()
        };
        var header = new InspectorHeader(icon, title, path);
        if (clip?.Text is { } titleLayer)
        {
            if (pin is null)
            {
                header.AddAction("OpenWindow", "InspectorDetached", () => Window.Workbench.Float(WorkbenchPanel.Styles));
            }
            header.AddMenu("SaveAs", "SaveAs", () => _ = RunAsync(() =>
            {
                var style = TextStyles.Snapshot(TextStyles.Resolve(titleLayer, Document.Resources));
                var copy = CreateResource(UiLanguage.Get("ProjectTextStyle"), ".nvstyle", id => SerializeStyle(id, style));
                EditStyleResource(copy);
                return Task.CompletedTask;
            }));
            if (titleLayer.StyleId is { } styleId)
            {
                header.AddMenu("Edit", "StyleManage", () => _ = RunAsync(() => ResourceCommandAsync("Open", styleId)));
            }
        }
        if (track is not null && (pin is not null || SequenceEditor.SelectedClips.Count <= 1))
        {
            var locked = TimelineProperties.IsLocked(Document.Sequence, track);
            if (locked)
            {
                var owner = Document.Sequence.Hierarchy(track).Last(t => t.Locked);
                AddInspectorMenu(header, "Unlock", "SequenceUnlock", () => SequenceEditor.Commit(s =>
                    TimelineProperties.ChangeTrack(s, owner.Id, t => t with { Locked = false })));
            }
            if (!editingEffectInput && selection.KeyTime.HasValue)
            {
                AddInspectorMenu(header, "Undo", "SequenceReturn", () => SequenceEditor.Select(new(track.Id, clip?.Id)), !locked);
            }
            else
            {
                if (clip is { Kind: ClipKind.Video, IncludeAudio: true })
                {
                    AddInspectorMenu(header, "Audio", "SequenceExtract", () => SequenceEditor.Extract(clip.Id), !locked);
                }
                CompositionActions(header, track, clip);
            }
        }
        AddPinActions(header, title, selection, null, pin);
        return header;
    }

    private void RefreshAssetTitles()
    {
        if (inspectedAssets is [var id] && assets.Model.Find(id) is { } row)
        {
            inspectedTitle = row.DisplayName;
            Update(mainProperties, inspectedTitle);
        }
        foreach (var pin in pinnedInspectors)
        {
            if (pin.ResourceId is { } resourceId && assets.Model.Find(resourceId) is { } item)
            {
                pin.Title = item.DisplayName;
                pin.Tool.Title = UiLanguage.Format("InspectorPinnedTitle", pin.Title);
                Update(pin.Fields, pin.Title);
            }
        }

        static void Update(Panel fields, string title)
        {
            if (fields.Children.FirstOrDefault() is InspectorHeader header)
            {
                header.InspectorTitle.Text = title;
            }
        }
    }

    private void BuildSharedInspector(Guid id, PinnedInspector? pin)
    {
        properties.Children.Clear();
        if (assets.Model.Find(id) is not { } item)
        {
            InspectorMissing(pin, false);
            return;
        }
        var header = new InspectorHeader(item.Icon, item.DisplayName, item.FilePath ?? "", asset: true);
        AppendInspectorScriptMenus(header, item.Id, InspectorTargetName(item));
        var isStyle = item is { Missing: false, Type: "TextStyle" };
        AddPinActions(header, item.DisplayName, default, id, pin);
        AddAssetActions(header, item, pin);
        try
        {
            if (isStyle)
            {
                BuildStyles(pin, properties, id);
            }
            else if (item is { Type: "Material", Resource: { Missing: false } material })
            {
                BuildMaterial(material, header);
            }
            else
            {
                InspectAsset(item);
            }
            if (!item.Missing && !item.IsFolder && File is { } file)
            {
                ShowAssetPreview(pin?.Tool ?? MainInspector, file, item);
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or ArgumentException)
        {
            properties.Children.Add(new TextBlock { Text = ex.Message, TextWrapping = TextWrapping.Wrap });
        }
        properties.Children.Insert(0, header);
    }

    private void AddPinActions(InspectorHeader header, string title, TimelineSelection selection, Guid? resource,
        PinnedInspector? pin)
    {
        if (pin is not null)
        {
            pin.Title = title;
            pin.Tool.Title = UiLanguage.Format("InspectorPinnedTitle", title);
            if (TopLevel.GetTopLevel(pin.Tool.Body) is FloatingWorkbenchWindow floating)
            {
                floating.ShowTitle();
            }
            header.AddAction("Reveal", "InspectorLocate", () => _ = RunAsync(() => LocatePinnedAsync(pin)));
            header.AddAction("Lock", "InspectorUnpin", () => Window.Workbench.CloseInspector(pin.Tool));
        }
        else if (resource.HasValue || SequenceEditor.SelectedClips.Count <= 1)
        {
            header.AddAction("Pin", "InspectorPin", () => PinInspector(selection, resource, title));
        }
    }

    private void PinInspector(TimelineSelection selection, Guid? resource, string title)
    {
        var pin = new PinnedInspector(SequenceEditor, selection, resource, title);
        if (!resource.HasValue && selection.ClipId.HasValue)
        {
            pin.Text.Start = textSelection.Start;
            pin.Text.End = textSelection.End;
        }
        var scroll = InspectorScroll(pin.Page, pin);
        void Focus()
        {
            historyEditor = null;
            projectScope = pin.ResourceId.HasValue && pin.ResourceId != Document.TimelineId;
            UpdateHistoryLabels();
        }
        pin.Tool = Window.Workbench.PinInspector(UiLanguage.Format("InspectorPinnedTitle", title), scroll);
        pin.Tool.DockHost.AddHandler(InputElement.PointerPressedEvent, (_, _) => Focus(), RoutingStrategies.Tunnel, true);
        pin.Tool.DockHost.GotFocus += (_, _) => Focus();
        ConnectInspector(pin.Tool, pin);
        pinnedInspectors.Add(pin);
        RefreshPinned(pin);
    }

    private async Task LocatePinnedAsync(PinnedInspector pin)
    {
        if (pin.ResourceId is { } resource)
        {
            Window.ShowPanel(WorkbenchPanel.Assets);
            assets.SelectResource(resource);
            return;
        }
        if (pin.TimelineId != Document.TimelineId)
        {
            await SwitchTimelineAsync(pin.TimelineId);
        }
        if (ResolvePinnedSelection(pin))
        {
            Window.ShowPanel(WorkbenchPanel.Timeline);
            SequenceEditor.Select(pin.Selection);
        }
    }

    private bool ResolvePinnedSelection(PinnedInspector pin)
    {
        if (pin.TimelineId != Document.TimelineId || !pinnedInspectors.Contains(pin))
        {
            return false;
        }
        var selection = pin.Selection;
        if (selection.MarkerId is { } marker)
        {
            return Document.Sequence.Markers.Any(m => m.Id == marker);
        }
        var track = Document.Sequence.Tracks.FirstOrDefault(t => selection.ClipId is { } id
            ? t.Clips.Any(c => c.Id == id) : t.Id == selection.TrackId);
        var clip = track?.Clips.FirstOrDefault(c => c.Id == selection.ClipId);
        if (track is null)
        {
            return false;
        }
        if (selection.EffectId is { } effect && !InspectorEffects(track, clip).Any(e => e.Id == effect))
        {
            selection = new(track.Id, clip?.Id);
        }
        pin.Selection = selection with { TrackId = track.Id };
        return selection.KeyTime is not { } time || SequenceEditor.Channel(pin.Selection)?.Curve?.KeyAt(time) is not null;
    }

    private void InspectorMissing(PinnedInspector? pin, bool other)
    {
        var header = new InspectorHeader("Warning", pin?.Title ?? inspectedTitle, "");
        if (pin is not null)
        {
            if (other)
            {
                header.AddAction("Reveal", "InspectorLocate", () => _ = RunAsync(() => LocatePinnedAsync(pin)));
            }
            header.AddAction("Lock", "InspectorUnpin", () => Window.Workbench.CloseInspector(pin.Tool));
        }
        properties.Children.Add(header);
        properties.Children.Add(InspectorRow.Description(UiLanguage.Resource(other ? "InspectorOtherTimeline" : "InspectorUnavailable")));
    }

    private void RefreshPinnedInspectors()
    {
        foreach (var pin in pinnedInspectors.ToArray())
        {
            RefreshPinned(pin);
        }
    }

    private void RefreshPinned(PinnedInspector pin)
    {
        // Only the destination panel changes during assembly. All editors use the live controller.
        var previous = buildingInspector;
        buildingInspector = pin;
        try
        {
            if (pin.ResourceId is { } resource)
            {
                BuildSharedInspector(resource, pin);
                return;
            }
            if (!ResolvePinnedSelection(pin))
            {
                pin.Fields.Children.Clear();
                InspectorMissing(pin, pin.TimelineId != Document.TimelineId && Document.Timelines.Any(t => t.Id == pin.TimelineId));
                return;
            }
            pin.Fields.Children.Clear();
            ShowSequenceProperties(pin.Selection);
            pin.Fields.Children.Insert(0, SelectionHeader(pin.Selection, pin));
        }
        finally
        {
            buildingInspector = previous;
        }
    }
}
