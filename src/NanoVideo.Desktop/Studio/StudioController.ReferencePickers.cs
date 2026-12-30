using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.VisualTree;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private AssetReferencePicker ReferencePicker(AssetReferenceField target, (Guid? Id, string Name)[] options,
        Guid? selected, string name, Action<Guid?>? assign = null, bool mixed = false, bool thumbnail = true)
    {
        var index = mixed ? -1 : Array.FindIndex(options, item => item.Id == selected);
        var picker = new ComboBox
        {
            Name = name, ItemsSource = options.Select(item => item.Name).ToArray(),
            SelectedIndex = index, HorizontalAlignment = HorizontalAlignment.Stretch,
            PlaceholderText = index < 0 ? UiLanguage.Get(mixed ? "VectorMixed" : "Missing") : null
        };
        return ReferencePicker(target, picker, options.Select(item => item.Id).ToArray(), assign, thumbnail: thumbnail);
    }

    private AssetReferencePicker ReferencePicker(AssetReferenceField target, ComboBox picker, Guid?[] options,
        Action<Guid?>? assign = null, bool draft = false, bool thumbnail = true)
    {
        var original = Document;
        var path = File?.Path;
        var selected = picker.SelectedIndex;
        var updating = false;
        var type = string.Join(" / ", target.AcceptedTypes.Select(ReferenceType));
        var action = target.Field == nameof(TextLayer.StyleId) ? UiLanguage.Resource("InspectorLinkStyle") :
            UiLanguage.Resource("InspectorAssignAsset", type);

        bool Current() => ReferenceEquals(original, Document) && path == File?.Path && picker.IsAttachedToVisualTree();

        Guid? ReferenceAt(int index) => index >= 0 && index < options.Length
            ? options[index] ?? (target.IsInherited ? target.AssetId : null)
            : null;

        void Ping()
        {
            if (Current() && ReferenceAt(picker.SelectedIndex) is { } id)
            {
                TryPingAsset(id);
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

        bool Set(Guid? id)
        {
            if (!ReferenceEquals(original, Document) || path != File?.Path || target.Locked || !picker.IsEffectivelyEnabled)
            {
                return false;
            }
            try
            {
                if (assign is not null)
                {
                    if (!draft && id is { } value && value != Guid.Empty)
                    {
                        var row = assets.Model.Find(value) ?? throw ReferenceChanged();
                        if (CheckCandidate(target, row, true) is { } reason)
                        {
                            throw new InvalidOperationException(reason);
                        }
                    }
                    if (!draft && selected >= 0 && !target.IsInherited && id == target.AssetId)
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
                transport.Status = error.Message;
                return false;
            }
        }

        var control = new AssetReferencePicker(picker, action, Reject, row =>
        {
            var index = Array.IndexOf(options, (Guid?)row.Id);
            if (index < 0)
            {
                return false;
            }
            if (draft)
            {
                picker.SelectedIndex = index;
                return picker.SelectedIndex == index;
            }
            return Set(row.Id);
        }, Ping)
        {
            Name = "AssetReference", Tag = target, IsEnabled = !target.Locked
        };
        control.OpenRequested += () =>
        {
            if (Current() && ReferenceAt(picker.SelectedIndex) is { } id &&
                assets.Model.Find(id) is { Missing: false } row)
            {
                assets.Model.Activate(row);
            }
        };
        picker.SelectionChanged += (_, _) =>
        {
            var index = picker.SelectedIndex;
            if (updating || index < 0 || index >= options.Length || index == selected && !draft)
            {
                return;
            }
            if (!Set(options[index]) || !draft && assign is null && ReferenceEquals(original, Document))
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
        if (thumbnail && target.AcceptedTypes.Any(typeName => typeName is "Material" or "Image" or "Video"))
        {
            control.EnablePreview(index =>
            {
                var inherited = index >= 0 && options[index] is null && target.IsInherited;
                return DescribeChoice(target, index, ReferenceAt(index), control.LabelAt(index), inherited);
            }, Current);
        }
        if (target.AssetId is { } value && assets.Model.Find(value) is { } current)
        {
            ToolTip.SetTip(control, current.FilePath ?? current.Name);
            control.ContextMenu = new ContextMenu();
            control.ContextMenu.Items.Add(WorkbenchMenu.Item("Reveal", UiLanguage.Get("InspectorLocate"), () => LocateAsset(value)));
        }
        return control;
    }
}
