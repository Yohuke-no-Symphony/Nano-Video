using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.VisualTree;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private AssetReferencePicker ReferencePicker(AssetReferenceField target, (Guid? Id, string Name)[] options,
        Guid? selected, string name, Action<Guid?>? assign = null, bool mixed = false, bool thumbnail = true,
        BuiltinChoice[]? builtins = null)
    {
        builtins ??= [];
        var index = Array.FindIndex(builtins, item => item.Selected);
        if (index < 0 && !mixed)
        {
            var assetIndex = Array.FindIndex(options, item => item.Id == selected);
            index = assetIndex < 0 ? -1 : builtins.Length + assetIndex;
        }
        var picker = new ComboBox
        {
            Name = name, ItemsSource = builtins.Select(item => item.Name).Concat(options.Select(item => item.Name)).ToArray(),
            SelectedIndex = index, HorizontalAlignment = HorizontalAlignment.Stretch,
            PlaceholderText = index < 0 ? UiLanguage.Get(mixed ? "VectorMixed" : "Missing") : null
        };
        return ReferencePicker(target, picker, [.. new Guid?[builtins.Length], .. options.Select(item => item.Id)],
            assign, thumbnail: thumbnail, builtins: builtins);
    }

    private AssetReferencePicker ReferencePicker(AssetReferenceField target, ComboBox picker, Guid?[] options,
        Action<Guid?>? assign = null, bool draft = false, bool thumbnail = true,
        BuiltinChoice[]? builtins = null)
    {
        var original = Document;
        var project = ProjectId;
        var path = File?.Path;
        var selected = picker.SelectedIndex;
        var updating = false;
        var type = string.Join(" / ", target.AcceptedTypes.Select(ReferenceType));
        var action = target.Field == nameof(TextLayer.StyleId) ? UiLanguage.Resource("InspectorLinkStyle") :
            UiLanguage.Resource("InspectorAssignAsset", type);

        bool Current() => project == ProjectId && ReferenceEquals(original, Document) && path == File?.Path &&
            picker.IsAttachedToVisualTree();

        Guid? ReferenceAt(int index) => index >= 0 && index < options.Length
            ? options[index] ?? (target.IsInherited ? target.AssetId : null)
            : null;

        void Ping()
        {
            if (Current() && ReferenceAt(picker.SelectedIndex) is { } id)
            {
                if (target.AcceptsTimeline(original.Sequence, id))
                {
                    PingTimelineObject(id);
                }
                else
                {
                    TryPingAsset(id);
                }
            }
        }

        string? Reject(AssetTreeRow row)
        {
            if (!Current())
            {
                return UiLanguage.Get("InspectorReferenceGone");
            }
            return CheckCandidate(target, row, false) ?? (!options.Contains(row.Id) ? WrongAsset(target.AcceptedTypes).Message : null);
        }

        bool Set(int index)
        {
            if (!Current() || target.Locked || !picker.IsEffectivelyEnabled)
            {
                return false;
            }
            try
            {
                if (builtins is not null && index < builtins.Length)
                {
                    builtins[index].Select();
                    return !ReferenceEquals(original, Document);
                }
                var id = options[index];
                if (assign is not null)
                {
                    if (!draft && id is { } value && value != Guid.Empty)
                    {
                        if (CheckCandidate(original, target, assets.Model.Describe(value), true) is { } reason)
                        {
                            throw new InvalidOperationException(reason);
                        }
                    }
                    if (!draft && selected >= 0 && !target.IsInherited && index == selected)
                    {
                        return true;
                    }
                    assign(id);
                }
                else
                {
                    var next = SetReference(original, target.ObjectId, target.Field, id, target.Address);
                    if (next == original)
                    {
                        return true;
                    }
                    if (next.Resources != original.Resources)
                    {
                        var old = original.Resources.Single(r => r.Id == target.ObjectId);
                        SaveInspectorResource(old, next.Resources.Single(r => r.Id == old.Id).Source);
                    }
                    else if (next.Sequence != original.Sequence)
                    {
                        SequenceEditor.Commit(sequence => sequence == original.Sequence ? next.Sequence : throw ReferenceChanged());
                    }
                    else
                    {
                        Edit(next);
                    }
                }
                return true;
            }
            catch (Exception error) when (error is InvalidOperationException or IOException or InvalidDataException or
                ArgumentException or JsonException or UnauthorizedAccessException)
            {
                var failure = error is IOException or JsonException or UnauthorizedAccessException;
                LogEditorMessage(failure ? "Error" : "Warning", "Asset", error.Message,
                    assetId: original.Resources.Any(item => item.Id == target.ObjectId) ? target.ObjectId : null,
                    stack: failure ? error.StackTrace : null);
                return false;
            }
        }

        string[] allowedTypes = [.. target.AcceptedTypes, .. builtins?.Select(item => item.Id) ?? [],
            .. target.TimelineSourceKind.HasValue ? new[] { "Track", "Clip" } : []];
        bool Drop(Guid id)
        {
            var index = Array.IndexOf(options, (Guid?)id);
            if (index < 0)
            {
                return false;
            }
            if (draft)
            {
                picker.SelectedIndex = index;
                return picker.SelectedIndex == index;
            }
            return Set(index);
        }
        string? TimelineDrop(TimelineObjectDrag drag, bool dropping)
        {
            if (!Current() || project != drag.ProjectId || !ReferenceEquals(original, drag.Document))
            {
                return UiLanguage.Get("InspectorReferenceGone");
            }
            if (!options.Contains(drag.Id) || !target.AcceptsTimeline(original.Sequence, drag.Id))
            {
                return UiLanguage.Get("PickerIncompatible");
            }
            return !dropping || Drop(drag.Id) ? null : UiLanguage.Get("InspectorReferenceGone");
        }
        var control = new AssetReferencePicker(picker, action, Current, Describe, allowedTypes, Reject, row => Drop(row.Id), Ping)
        {
            Name = "AssetReference", Tag = target, IsEnabled = !target.Locked,
            TimelineDrop = target.AllowsTimeline ? TimelineDrop : null
        };
        control.OpenRequested += () =>
        {
            if (!Current() || ReferenceAt(picker.SelectedIndex) is not { } id)
            {
                return;
            }
            if (target.AcceptsTimeline(original.Sequence, id))
            {
                PingTimelineObject(id, select: true);
            }
            else if (assets.Model.Find(id) is { Missing: false } row)
            {
                if (row.Type is "RigAnimation" or "RigAnimator")
                {
                    // Opening a .nvanim in the project browser previews it on the rig instead.
                    _ = RunAsync(() => ResourceCommandAsync("EditMotion", id));
                }
                else if (row.Timeline && target.Field == nameof(ClipComponentStack.Content) &&
                    Document.Sequence.Tracks.Any(track => track.Clips.Any(clip =>
                        clip.Id == target.ObjectId && clip.CompositionId == id)))
                {
                    SequenceEditor.EnterComposition(id);
                }
                else
                {
                    assets.Model.Activate(row);
                }
            }
        };
        picker.SelectionChanged += (_, _) =>
        {
            var index = picker.SelectedIndex;
            if (updating || index < 0 || index >= options.Length || index == selected && !draft)
            {
                return;
            }
            if (!Set(index) || !draft && assign is null && ReferenceEquals(original, Document))
            {
                updating = true;
                picker.SelectedIndex = selected;
                updating = false;
            }
            else if (draft)
            {
                selected = index;
            }
        };
        AssetChoice Describe(int index, string label)
        {
            if (index >= 0 && builtins is not null && index < builtins.Length)
            {
                return builtins[index].Describe(index);
            }
            var inherited = index >= 0 && options[index] is null && target.IsInherited;
            var choice = DescribeChoice(target, index, ReferenceAt(index), label, inherited);
            if (index >= 0 && options[index] is null)
            {
                return choice with
                {
                    Id = null,
                    Kind = target.InheritedFrom.HasValue ? AssetChoiceKind.Inherit : AssetChoiceKind.Clear
                };
            }
            return choice;
        }
        if (target.IsInherited)
        {
            control.ReferenceConfirmed += index => Set(index);
        }
        var large = thumbnail && !target.AllowsTimeline &&
            target.AcceptedTypes.Any(typeName => typeName is "Material" or "Image" or "Video");
        control.TrackFileNames(assets.Model);
        control.EnablePreview(compact: !large, thumbnail: thumbnail);
        if (target.AssetId is { } value && assets.Model.Find(value) is { } current)
        {
            ToolTip.SetTip(control, current.FilePath ?? current.Name);
            control.ContextMenu = new ContextMenu();
            control.ContextMenu.Items.Add(WorkbenchMenu.Item("Reveal", UiLanguage.Get("InspectorLocate"), () => LocateAsset(value)));
        }
        return control;
    }

    // Editor drafts own their selection and undo stack. Resolve IDs from the current list after each draft change.
    private AssetReferencePicker DraftReferencePicker(AssetReferenceField target, ComboBox picker, string title,
        Func<bool> active, Func<int, Guid?> choice, Action<Guid>? open)
    {
        var project = ProjectId;
        var offset = target.CanClear ? 1 : 0;
        bool Current() => project == ProjectId && active() && picker.IsAttachedToVisualTree();
        Guid? Selected() => picker.SelectedIndex < offset ? null : choice(picker.SelectedIndex - offset);
        AssetChoice Describe(int index, string label)
        {
            if (target.CanClear && index == 0)
            {
                return DescribeChoice(target, index, null, label, false);
            }
            return index >= offset && choice(index - offset) is { } id
                ? DescribeChoice(target, index, id, assets.Model.Find(id)?.Name ?? label, false)
                : new(index, null, label, "", "Warning", false, UiLanguage.Get("Missing"));
        }
        int IndexOf(Guid id)
        {
            for (var index = offset; index < picker.ItemCount; index++)
            {
                if (choice(index - offset) == id)
                {
                    return index;
                }
            }
            return -1;
        }
        string? Reject(AssetTreeRow row)
        {
            if (!Current() || assets.Model.Find(row.Id) != row || row.Missing)
            {
                return UiLanguage.Get("InspectorReferenceGone");
            }
            return IndexOf(row.Id) < 0 ? UiLanguage.Get("PickerIncompatible") : null;
        }
        bool Assign(AssetTreeRow row)
        {
            var index = IndexOf(row.Id);
            if (index < 0)
            {
                return false;
            }
            picker.SelectedIndex = index;
            return Selected() == row.Id;
        }
        void Ping()
        {
            if (Current() && Selected() is { } id)
            {
                TryPingAsset(id);
            }
        }
        var field = new AssetReferencePicker(picker, UiLanguage.Resource(title), Current, Describe,
            target.AcceptedTypes, Reject, Assign, Ping);
        field.TrackFileNames(assets.Model);
        field.EnablePreview(compact: true, thumbnail: target.AcceptedTypes.Contains("Image"));
        if (open is not null)
        {
            field.OpenRequested += () =>
            {
                if (Current() && Selected() is { } id)
                {
                    open(id);
                }
            };
        }
        return field;
    }

    private void PingTimelineObject(Guid id, bool select = false)
    {
        if (Closing || Document.Sequence.Tracks.FirstOrDefault(track =>
                track.Id == id || track.Clips.Any(clip => clip.Id == id)) is not { } owner)
        {
            return;
        }
        Window.Workbench.Show(WorkbenchPanel.Timeline, focus: false);
        var clip = owner.Clips.FirstOrDefault(item => item.Id == id);
        tracks.Ping(owner, clip);
        if (select)
        {
            SequenceEditor.Select(new(owner.Id, clip?.Id));
            Window.Workbench.Show(WorkbenchPanel.Properties, focus: false);
        }
    }
}
