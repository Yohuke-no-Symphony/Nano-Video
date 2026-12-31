using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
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

    private ScrollViewer InspectorScroll(ScrollViewer scroll, PinnedInspector? pin)
    {
        var fields = (StackPanel)scroll.Content!;
        fields.Children.CollectionChanged += (_, _) =>
        {
            if (fields.Children.Count == 0)
            {
                var tool = pin?.Tool ?? MainInspector;
                tool.Footer.Content = null;
                tool.Preview.Content = null;
            }
        };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        var step = 0d;
        timer.Tick += (_, _) =>
        {
            var y = scroll.Offset.Y;
            scroll.Offset = new(scroll.Offset.X, y + step);
            if (scroll.Offset.Y == y)
            {
                timer.Stop();
            }
        };
        scroll.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            if (e.DataTransfer.TryGetValue(InspectorCard.Format) is not { } source || !fields.Children.Contains(source))
            {
                timer.Stop();
                return;
            }
            const double EDGE = 36;
            var y = e.GetPosition(scroll).Y;
            step = Math.Clamp(Math.Max(0, y - scroll.Bounds.Height + EDGE) - Math.Max(0, EDGE - y), -EDGE, EDGE) / 3;
            if (step == 0)
            {
                timer.Stop();
            }
            else if (!timer.IsEnabled)
            {
                timer.Start();
            }
        }, RoutingStrategies.Bubble, true);
        scroll.AddHandler(DragDrop.DragLeaveEvent, (_, _) => timer.Stop(), RoutingStrategies.Bubble, true);
        scroll.AddHandler(DragDrop.DropEvent, (_, _) => timer.Stop(), RoutingStrategies.Bubble, true);
        scroll.DetachedFromVisualTree += (_, _) => timer.Stop();
        return scroll;
    }

    private void ConnectInspector(WorkbenchTool tool, PinnedInspector? pin)
    {
        var page = tool.DockHost;
        string? rejection = null;
        DragDrop.SetAllowDrop(page, true);
        page.AddHandler(DragDrop.DragOverEvent, Drop);
        page.AddHandler(DragDrop.DropEvent, Drop);
        page.AddHandler(DragDrop.DragLeaveEvent, (_, _) => rejection = null, RoutingStrategies.Bubble, true);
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
                // Rejected drags may never send a Drop event. Report once when the pointer enters.
                if (rejection != reason)
                {
                    LogEditorMessage("Warning", "Timeline", reason, assetId: row.Id, timelineId: Document.TimelineId);
                }
                rejection = e.RoutedEvent == DragDrop.DropEvent ? null : reason;
                return;
            }
            rejection = null;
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
        var card = CreateCard(id, slot, icon, title, summary, build);
        properties.Children.Add(card);
        return card;
    }

    private InspectorCard CreateCard(Guid id, string slot, string icon, UiLabel title, string summary, Action build,
        bool defer = false)
    {
        var pin = buildingInspector;
        var state = pin?.Collapsed ?? collapsedCards;
        var card = new InspectorCard(id, slot, icon, title, summary, !state.Contains((id, slot)), Populate, defer);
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

    private MenuItem AddInspectorMenu(Control owner, string icon, string key, Action execute,
        bool enabled = true, int? index = null, MenuItem? parent = null)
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
        if (parent is not null)
        {
            var child = WorkbenchMenu.Item(icon, "", Invoke, enabled);
            UiLanguage.Bind(child, MenuItem.HeaderProperty, key);
            parent.Items.Add(child);
            return child;
        }
        var item = owner switch
        {
            InspectorHeader header => header.AddMenu(icon, key, Invoke),
            InspectorCard card => card.AddMenu(icon, key, Invoke, index),
            _ => throw new ArgumentException(nameof(owner))
        };
        item.IsEnabled = enabled;
        return item;
    }

    private void ToggleCard(InspectorCard card, bool enabled, Action<bool> toggle, string name = "ComponentEnabled")
    {
        var check = new CheckBox
        {
            Name = name, IsChecked = enabled, Classes = { "componentSwitch" },
            MinWidth = 0, Width = 22, Height = 24, MinHeight = 0, Padding = default,
            HorizontalContentAlignment = HorizontalAlignment.Center
        };
        UiLanguage.Bind(check, ToolTip.TipProperty, "SequenceEnable");
        UiLanguage.Bind(check, AutomationProperties.NameProperty, "SequenceEnable");
        var document = Document;
        check.Click += (_, _) => _ = RunAsync(() =>
        {
            var original = Document;
            try
            {
                if (!closing && !Operations.IsEditingRestricted && check.IsEffectivelyEnabled &&
                    check.IsAttachedToVisualTree() && ReferenceEquals(document, Document))
                {
                    toggle(check.IsChecked == true);
                }
            }
            finally
            {
                // A rejected edit leaves the document untouched without throwing.
                if (ReferenceEquals(original, Document))
                {
                    check.IsChecked = enabled;
                }
            }
            return Task.CompletedTask;
        });
        card.SetToggle(check);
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

    private void ArrangeCards(Track track, Clip? clip, IEnumerable<InspectorCard> cards)
    {
        var panel = properties;
        var pin = buildingInspector;
        var owner = clip?.Id ?? track.Id;
        var document = Document;
        var order = ComponentOrder.List(track, clip);
        var byKey = cards.ToDictionary(Key);
        var editable = !TimelineProperties.IsLocked(document.Sequence, track);
        for (var i = 0; i < order.Length; i++)
        {
            var position = i;
            var key = order[i];
            var card = byKey[key];
            AddInspectorMenu(card, "Max", "InspectorMoveUp", () => Move(key, order[position - 1], false),
                editable && position > 0, 0);
            AddInspectorMenu(card, "Min", "InspectorMoveDown", () => Move(key, order[position + 1], true),
                editable && position + 1 < order.Length, 1);
            if (editable && order.Length > 1)
            {
                card.AllowReorder(source => !closing && !Operations.IsEditingRestricted &&
                    ReferenceEquals(document, Document) && panel.IsEffectivelyEnabled &&
                    panel.Children.Contains(source) && source.Slot != "Transform",
                    (source, after) => Move(Key(source), key, after));
            }
            var type = card.Slot;
            if (type == "Script")
            {
                var script = (clip?.Components ?? track.Components).FirstOrDefault(component => component.Id == card.Id);
                type = CurrentComponents.FirstOrDefault(schema => schema.ScriptId == script?.ScriptId)?.TypeName ?? type;
            }
            AppendInspectorScriptMenus(card, card.Id, type);
            panel.Children.Add(card);
        }

        static ComponentOrderKey Key(InspectorCard card) => new(card.Slot, card.Id);

        void Move(ComponentOrderKey source, ComponentOrderKey target, bool after)
        {
            if (pin is not null && !ResolvePinnedSelection(pin))
            {
                return;
            }
            SequenceEditor.Commit(sequence => ComponentOrder.Move(sequence, owner, source, target, after));
            Dispatcher.UIThread.Post(() =>
            {
                if (panel.IsAttachedToVisualTree() &&
                    panel.Children.OfType<InspectorCard>().FirstOrDefault(c => Key(c) == source) is { } moved)
                {
                    moved.BringIntoView(new(0, 0, moved.Bounds.Width, 32));
                }
            }, DispatcherPriority.Loaded);
        }
    }

    private void InspectHostComponents(Track track, Clip? clip)
    {
        var host = clip?.Id ?? track.Id;
        if (clip is not null || track.Kind == TrackKind.Group)
        {
            var value = clip?.Transform ?? track.Transform;
            var card = AddCard(host, "Transform", "ClipTransform", UiLanguage.Resource("SequenceTransform"),
                $"{value.Position.X:0.##}, {value.Position.Y:0.##} · {value.Opacity:P0}", () => InspectTransform(track, clip));
            AddInspectorMenu(card, "Plus", "SequenceAddTransform", () => SequenceEditor.AddTransform(host),
                !TimelineProperties.IsLocked(Document.Sequence, track));
        }
        List<InspectorCard> cards = [];
        if (clip is not null)
        {
            var source = Document.Assets.FirstOrDefault(asset => asset.Id == clip.AssetId)?.Name ??
                Document.Timelines.FirstOrDefault(timeline => timeline.Id == clip.CompositionId)?.Name ??
                clip.Text?.Content ?? clip.Name;
            var preserveSound = new CheckBox
            {
                Name = "PreserveOriginalAudio", Content = UiLanguage.Get("ComponentKeepSound"), IsVisible = false
            };
            var card = CreateCard(host, "Content", "Layers", UiLanguage.Resource("ClipPrimaryContent"), source, () =>
            {
                InspectPrimaryContent(track, clip, preserveSound);
                InspectLayer(track, clip);
                if (clip.HasPicture && clip.CompositionId is { } childId &&
                    Document.Timelines.FirstOrDefault(t => t.Id == childId) is { } child)
                {
                    InspectTimelineInputs(track, clip);
                    InspectInstanceFields(clip, child);
                }
                if (clip.Text is not null)
                {
                    var typography = WorkbenchTemplates.FieldGroup();
                    typography.Name = "InspectorTypography";
                    properties.Children.Add(typography);
                    BuildStyles(buildingInspector, typography, null);
                }
            });
            AddContentMenu(card, track, clip, preserveSound);
            cards.Add(card);
            if (clip.Kind != ClipKind.Empty)
            {
                ToggleCard(card, !clip.ContentDisabled, value =>
                    SequenceEditor.Commit(s => TimelineProperties.ChangeClip(s, host,
                        current => current with { ContentDisabled = !value })), "ComponentSourceEnabled");
            }
            if (clip.Mask is { } mask)
            {
                var maskCard = CreateCard(host, "Mask", "Region", UiLanguage.Resource("ComponentMask"),
                    $"{mask.Width:0.##} × {mask.Height:0.##}", () => InspectMask(track, clip));
                ToggleCard(maskCard, !mask.Disabled, enabled => SequenceEditor.Commit(s =>
                    TimelineProperties.ChangeClip(s, host, current => current with
                    {
                        Mask = mask with { Disabled = !enabled }
                    })), "MaskEnabled");
                AddInspectorMenu(maskCard, "Trash", "ComponentRemove", () => SequenceEditor.Commit(s =>
                    TimelineProperties.ChangeClip(s, host, current => LayerClips.SetMask(Document, current, false))),
                    !TimelineProperties.IsLocked(Document.Sequence, track));
                cards.Add(maskCard);
            }
        }
        // Once the headers alone fill the page, build the editors as they enter the viewport.
        var page = buildingInspector?.Page ?? mainInspectorPage;
        var height = page.Viewport.Height > 0 ? page.Viewport.Height : Window.ClientSize.Height;
        var effects = clip?.Effects ?? track.Effects;
        var defer = (effects.Length + effects.Count(e => e.Material is not null)) * 32 > height;
        cards.AddRange(InspectEffectCards(track, clip, defer));
        cards.AddRange(InspectComponents(track, clip));
        ArrangeCards(track, clip, cards);
        InspectMaterialCards(track, clip, defer);
        if (clip is null || clip.HasPicture)
        {
            InspectQueue(track, clip);
        }
        (buildingInspector?.Tool ?? MainInspector).Footer.Content = AddComponentButton(track, clip);
    }
}
