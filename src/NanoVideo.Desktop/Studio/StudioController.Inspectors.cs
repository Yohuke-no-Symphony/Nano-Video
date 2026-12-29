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
    private WorkbenchPanel inspectorSection = WorkbenchPanel.Properties;
    private Guid? inspectedResource;
    private bool inspectorsReady;

    private void InitializeInspectors()
    {
        inspectorsReady = true;
        Window.Workbench.InspectorLayoutChanged += InspectSelection;
        Window.Workbench.InspectorClosed += tool => pinnedInspectors.RemoveAll(pin => pin.Tool == tool);
        assets.Tree.SelectionChanged += (_, _) =>
        {
            if (assets.Tree.IsKeyboardFocusWithin && assets.Tree.SelectedItems?.Count == 1 &&
                assets.Tree.SelectedItem is AssetTreeRow { Resource: { Missing: false, Extension: ".nvmat" or ".nvstyle" } item })
            {
                InspectSharedResource(item, false);
            }
        };
        Opened += () =>
        {
            inspectedResource = null;
            foreach (var pin in pinnedInspectors.ToArray())
            {
                Window.Workbench.CloseInspector(pin.Tool);
            }
        };
        Changed += RefreshPinnedInspectors;
        UiLanguage.Changed += RefreshPinnedInspectors;
        Window.Closed += (_, _) => UiLanguage.Changed -= RefreshPinnedInspectors;
        InspectSelection();
    }

    private void FollowTimelineSelection(TimelineSelection selection)
    {
        inspectedResource = null;
        inspectorSection = selection.EffectId.HasValue && (!selection.KeyTime.HasValue || editingEffectInput)
            ? WorkbenchPanel.Effects
            : selection.Property is null && selection.ClipId is { } id &&
                Document.Sequence.Tracks.SelectMany(track => track.Clips).Any(clip => clip.Id == id && clip.Text is not null)
                ? WorkbenchPanel.Styles : WorkbenchPanel.Properties;
        var workbench = Window.Workbench;
        var panel = workbench.IsVisible(inspectorSection) ? inspectorSection : WorkbenchPanel.Properties;
        if (selection.EffectId.HasValue && !workbench.IsVisible(panel))
        {
            workbench.Show(panel);
        }
        else
        {
            workbench.SelectInspector(panel);
        }
    }

    private void InspectSharedResource(ProjectResource resource, bool activate = true)
    {
        inspectedResource = resource.Id;
        editingStyle = resource.Extension == ".nvstyle" ? resource.Id : null;
        if (editingStyle.HasValue)
        {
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

    private void InspectSelection()
    {
        if (!inspectorsReady)
        {
            InspectPrimaryProperties();
            return;
        }
        if (inspectedResource is { } resource)
        {
            BuildSharedInspector(resource, null);
            return;
        }
        if (selectedNode.HasValue || SequenceEditor.Selection == default || SequenceEditor.Document != Document)
        {
            InspectPrimaryProperties();
            if (!selectedNode.HasValue)
            {
                mainProperties.Children.Insert(0, new InspectorHeader("InspectorComposition", Document.TimelineName, Document.Name));
            }
            return;
        }
        var selection = SequenceEditor.Selection;
        var inline = inspectorSection != WorkbenchPanel.Properties && !Window.Workbench.IsVisible(inspectorSection);
        if (inline)
        {
            mainProperties.Children.Clear();
            Window.Workbench.ShowInline(inspectorSection, mainProperties);
        }
        else
        {
            InspectPrimaryProperties();
        }
        var section = inline ? inspectorSection : WorkbenchPanel.Properties;
        mainProperties.Children.Insert(0, SelectionHeader(selection, section, null));
    }

    private InspectorHeader SelectionHeader(TimelineSelection selection, WorkbenchPanel section, PinnedInspector? pin)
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
        var header = new InspectorHeader("InspectorInstance", title, path);
        void Select(WorkbenchPanel next)
        {
            if (pin is not null)
            {
                pin.Section = next;
                RefreshPinned(pin);
            }
            else if (next != WorkbenchPanel.Properties && Window.Workbench.IsVisible(next))
            {
                Window.ShowPanel(next);
            }
            else
            {
                inspectorSection = next;
                InspectSelection();
            }
        }
        if (track is not null && !selection.KeyTime.HasValue)
        {
            void Tab(WorkbenchPanel panel, string label) => header.AddSection(panel, label, panel == section, () => Select(panel));
            Tab(WorkbenchPanel.Properties, "InspectorGeneral");
            if (clip?.Text is not null)
            {
                Tab(WorkbenchPanel.Styles, "InspectorTypography");
            }
            Tab(WorkbenchPanel.Effects, "Panel.Effects");
        }
        if (pin is null && section != WorkbenchPanel.Properties)
        {
            header.AddAction("OpenWindow", "InspectorDetached", () => Window.Workbench.Float(section));
        }
        AddPinActions(header, title, selection, null, section, pin);
        return header;
    }

    private void BuildSharedInspector(Guid id, PinnedInspector? pin)
    {
        properties.Children.Clear();
        if (Document.Resources.FirstOrDefault(r => r.Id == id && !r.Missing) is not { } resource)
        {
            InspectorMissing(pin, false);
            return;
        }
        var header = new InspectorHeader("InspectorShared", resource.Name, resource.Path);
        var isStyle = resource.Extension == ".nvstyle";
        AddPinActions(header, resource.Name, default, id, isStyle ? WorkbenchPanel.Styles : WorkbenchPanel.Properties, pin);
        try
        {
            if (isStyle)
            {
                if (pin is null && !Window.Workbench.IsVisible(WorkbenchPanel.Styles))
                {
                    Window.Workbench.ShowInline(WorkbenchPanel.Styles, properties);
                }
                else
                {
                    BuildStyles(pin, properties, id);
                }
            }
            else
            {
                BuildMaterial(resource);
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or ArgumentException)
        {
            properties.Children.Add(new TextBlock { Text = ex.Message, TextWrapping = TextWrapping.Wrap });
        }
        properties.Children.Insert(0, header);
    }

    private void AddPinActions(InspectorHeader header, string title, TimelineSelection selection, Guid? resource,
        WorkbenchPanel section, PinnedInspector? pin)
    {
        if (pin is not null)
        {
            pin.Title = title;
            pin.Tool.Title = UiLanguage.Format("InspectorPinnedTitle", title);
            header.AddAction("Reveal", "InspectorLocate", () => _ = RunAsync(() => LocatePinnedAsync(pin)));
            header.AddAction("Lock", "InspectorUnpin", () => Window.Workbench.CloseInspector(pin.Tool));
        }
        else if (resource.HasValue || SequenceEditor.SelectedClips.Count <= 1)
        {
            header.AddAction("Pin", "InspectorPin", () => PinInspector(selection, resource, section, title));
        }
    }

    private void PinInspector(TimelineSelection selection, Guid? resource, WorkbenchPanel section, string title)
    {
        if (section == WorkbenchPanel.Effects && !selection.EffectId.HasValue &&
            Document.Sequence.Tracks.FirstOrDefault(t => t.Id == selection.TrackId) is { } track)
        {
            var clip = track.Clips.FirstOrDefault(c => c.Id == selection.ClipId);
            var active = clip?.Generator ?? InspectorEffects(track, clip).FirstOrDefault();
            var transition = clip is null ? null : SequenceEditor.TransitionInto(clip.Id);
            selection = selection with
            {
                EffectId = active?.Id, TransitionId = transition?.Effect.Id == active?.Id ? transition?.Id : null
            };
        }
        var pin = new PinnedInspector(SequenceEditor, selection, resource, section, title);
        if (section == WorkbenchPanel.Styles && !resource.HasValue)
        {
            pin.Text.Start = textSelection.Start;
            pin.Text.End = textSelection.End;
        }
        var scroll = new ScrollViewer { Content = pin.Fields };
        void Focus()
        {
            projectScope = pin.ResourceId.HasValue;
            UpdateHistoryLabels();
        }
        scroll.AddHandler(InputElement.PointerPressedEvent, (_, _) => Focus(), RoutingStrategies.Tunnel, true);
        scroll.GotFocus += (_, _) => Focus();
        pin.Tool = Window.Workbench.PinInspector(UiLanguage.Format("InspectorPinnedTitle", title), scroll);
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
        if (track is null || selection.EffectId is { } effect && !InspectorEffects(track, clip).Any(e => e.Id == effect))
        {
            return false;
        }
        pin.Selection = selection with { TrackId = track.Id };
        return selection.KeyTime is not { } time || SequenceEditor.Channel(pin.Selection)?.Curve?.KeyAt(time) is not null;
    }

    private void InspectorMissing(PinnedInspector? pin, bool other)
    {
        var header = new InspectorHeader(pin is { ResourceId: null } ? "InspectorInstance" : "InspectorShared", pin?.Title ?? "", "");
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
            if (pin.Section == WorkbenchPanel.Styles)
            {
                BuildStyles(pin, pin.Fields, null);
            }
            else if (pin.Section == WorkbenchPanel.Effects)
            {
                RefreshEffects(pin.Selection);
            }
            else
            {
                pin.Fields.Children.Clear();
                ShowSequenceProperties(pin.Selection);
            }
            pin.Fields.Children.Insert(0, SelectionHeader(pin.Selection, pin.Section, pin));
        }
        finally
        {
            buildingInspector = previous;
        }
    }
}
