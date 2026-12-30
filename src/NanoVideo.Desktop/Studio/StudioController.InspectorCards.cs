using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private StackPanel? cardFields;

    private WorkbenchTool MainInspector => Window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Properties);

    private ScrollViewer InspectorScroll(StackPanel fields, PinnedInspector? pin)
    {
        fields.Children.CollectionChanged += (_, _) =>
        {
            if (fields.Children.Count == 0)
            {
                (pin?.Tool ?? MainInspector).Footer.Content = null;
            }
        };
        return new() { Content = fields, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    }

    private void ConnectInspector(WorkbenchTool tool, PinnedInspector? pin)
    {
        var page = tool.DockHost;
        DragDrop.SetAllowDrop(page, true);
        page.AddHandler(DragDrop.DragOverEvent, Drop);
        page.AddHandler(DragDrop.DropEvent, Drop);
        void Drop(object? sender, DragEventArgs e)
        {
            if (e.Handled || e.Source is Visual target && target.FindAncestorOfType<AssetReferencePicker>(includeSelf: true) is not null)
            {
                return;
            }
            e.Handled = true;
            e.DragEffects = DragDropEffects.None;
            if (closing || Operations.IsEditingRestricted || !tool.Footer.IsEffectivelyEnabled ||
                tool.Footer.Content is not Button { Tag: TimelineSelection selection } ||
                AssetTreeView.DraggedRows(e) is not [{ Script: true, Missing: false } row] ||
                assets.Model.Find(row.Id) != row || e.DataTransfer.Contains(SourceDrag.Format))
            {
                return;
            }
            var reason = !CanEditOwner(selection) ? UiLanguage.Get("InspectorFieldLocked") :
                !assets.IsComponent(row.Id) ? UiLanguage.Get("InspectorScriptEntry") :
                ScriptRules.AttachmentError(Document.Sequence, selection.ClipId ?? selection.TrackId!.Value, row.Id);
            if (reason is not null)
            {
                transport.Status = reason;
                return;
            }
            e.DragEffects = DragDropEffects.Copy;
            if (e.RoutedEvent == DragDrop.DropEvent)
            {
                _ = RunAsync(() =>
                {
                    AttachComponent(row.Id, selection, pin);
                    return Task.CompletedTask;
                });
            }
        }
    }

    private InspectorCard AddCard(Guid id, string slot, string icon, UiLabel title, string summary, Action build)
    {
        var pin = buildingInspector;
        var state = pin?.Collapsed ?? collapsedCards;
        var card = new InspectorCard(id, slot, icon, title, summary, !state.Contains((id, slot)), Populate);
        card.ExpansionChanged += open =>
        {
            if (open)
            {
                state.Remove((id, slot));
            }
            else
            {
                state.Add((id, slot));
            }
        };
        properties.Children.Add(card);
        return card;

        void Populate(StackPanel panel)
        {
            var previous = buildingInspector;
            var fields = cardFields;
            buildingInspector = pin;
            cardFields = panel;
            try
            {
                build();
            }
            finally
            {
                cardFields = fields;
                buildingInspector = previous;
            }
        }
    }

    private void AddInspectorMenu(Control owner, string icon, string key, Action execute, bool enabled = true)
    {
        // A flyout can outlive its card when the selection changes or a pinned inspector closes.
        var document = Document;
        var pin = buildingInspector;
        void Invoke()
        {
            if (!enabled || closing || Operations.IsEditingRestricted || !ReferenceEquals(document, Document) ||
                !owner.IsAttachedToVisualTree() || !owner.IsEffectivelyEnabled || pin is not null && !ResolvePinnedSelection(pin))
            {
                return;
            }
            execute();
        }
        var item = owner switch
        {
            InspectorHeader header => header.AddMenu(icon, key, Invoke),
            InspectorCard card => card.AddMenu(icon, key, Invoke),
            _ => throw new ArgumentException(nameof(owner))
        };
        item.IsEnabled = enabled;
    }

    private void ToggleCard(InspectorCard card, bool enabled, Action<bool> toggle, string name = "ComponentEnabled")
    {
        var check = new CheckBox
        {
            Name = name, IsChecked = enabled, MinWidth = 0, Width = 24, MinHeight = 24, Padding = default,
            HorizontalContentAlignment = HorizontalAlignment.Center
        };
        UiLanguage.Bind(check, ToolTip.TipProperty, "SequenceEnable");
        UiLanguage.Bind(check, AutomationProperties.NameProperty, "SequenceEnable");
        check.Click += (_, _) => _ = RunAsync(() =>
        {
            var original = Document;
            try
            {
                if (!closing && !Operations.IsEditingRestricted && check.IsEffectivelyEnabled)
                {
                    toggle(check.IsChecked == true);
                }
            }
            finally
            {
                // TimelineEditor reports validation failures through Status without throwing.
                if (ReferenceEquals(original, Document))
                {
                    check.IsChecked = enabled;
                }
            }
            return Task.CompletedTask;
        });
        card.AddAction(check);
    }

    private static void RevealCard(StackPanel stack, Guid id, string? slot = null)
    {
        var card = stack.Children.OfType<InspectorCard>().FirstOrDefault(item => item.Id == id && (slot is null || item.Slot == slot));
        if (card is null)
        {
            return;
        }
        card.IsExpanded = true;
        Dispatcher.UIThread.Post(() =>
        {
            if (card.IsAttachedToVisualTree())
            {
                card.BringIntoView(new(0, 0, card.Bounds.Width, 38));
            }
        }, DispatcherPriority.Loaded);
    }

    private void SortCard(InspectorCard card, Guid owner, EffectInstance? item, EffectInstance[] effects)
    {
        var host = properties;
        card.AllowReorder(source =>
            !closing && !Operations.IsEditingRestricted && host.IsEffectivelyEnabled &&
            host.Children.Contains(source) && source.Slot == card.Slot &&
            (item is null || effects.Any(other => other.Id == source.Id && other.Stage == item.Stage)), source =>
            SequenceEditor.Commit(sequence => item is null
                ? ComponentEdits.Reorder(sequence, owner, source, card.Id)
                : TimelineProperties.ReorderEffect(sequence, owner, source, card.Id)));
    }

    private void InspectHostComponents(Track track, Clip? clip)
    {
        var host = clip?.Id ?? track.Id;
        if (clip is not null || track.Kind == TrackKind.Group)
        {
            var value = clip?.Transform ?? track.Transform;
            var card = AddCard(host, "Transform", "ClipTransform", UiLanguage.Resource("SequenceTransform"),
                $"{value.Position.X:0.##}, {value.Position.Y:0.##} · {value.Opacity:P0}", () => InspectTransform(track, clip));
            card.AddAction(WorkbenchIcon.Button("Plus", "SequenceAddTransform", () => SequenceEditor.AddTransform(host)));
        }
        if (clip is not null)
        {
            var source = Document.Assets.FirstOrDefault(asset => asset.Id == clip.AssetId)?.Name ??
                Document.Timelines.FirstOrDefault(timeline => timeline.Id == clip.CompositionId)?.Name ??
                clip.Text?.Content ?? clip.Name;
            var card = AddCard(host, "Content", "Layers", UiLanguage.Resource("ClipPrimaryContent"), source, () =>
            {
                InspectPrimaryContent(track, clip);
                InspectLayer(track, clip);
                if (clip.HasPicture && clip.CompositionId is { } childId &&
                    Document.Timelines.FirstOrDefault(t => t.Id == childId) is { } child)
                {
                    InspectInstanceFields(clip, child);
                }
                if (clip.Text is not null)
                {
                    var typography = new StackPanel { Name = "InspectorTypography", Spacing = 6 };
                    properties.Children.Add(typography);
                    BuildStyles(buildingInspector, typography, null);
                }
            });
            if (clip.Kind != ClipKind.Empty)
            {
                ToggleCard(card, !clip.ContentDisabled, value =>
                    SequenceEditor.Commit(s => TimelineProperties.ChangeClip(s, host,
                        current => current with { ContentDisabled = !value })), "ComponentSourceEnabled");
            }
            if (clip.Mask is { } mask)
            {
                AddCard(host, "Mask", "Region", UiLanguage.Resource("PortMask"),
                    $"{mask.Width:0.##} × {mask.Height:0.##}", () => InspectMask(track, clip));
            }
        }
        InspectEffectCards(track, clip);
        InspectComponents(track, clip);
        if (clip is null || clip.HasPicture)
        {
            InspectQueue(track, clip);
        }
        (buildingInspector?.Tool ?? MainInspector).Footer.Content = AddComponentButton(track, clip);
    }
}
