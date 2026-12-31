using Avalonia.Controls;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Rigs;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private event Action<Guid, Guid>? RigTargetChanged;

    private Control CreateRigPreview(AssetTreeRow row)
    {
        var preview = new RigInspectorPreview(File! with { Document = Document }, row.Resource!);
        if (preview.SourceRig is { } rig)
        {
            ConnectRigTarget(row.Id, () => rig, preview.Target, preview, preview.PreviewOn);
        }
        return preview;
    }

    private void ConnectRigTarget(Guid motion, Func<Guid> source, RigPreviewTarget control,
        Control area, Action<Guid> preview)
    {
        var project = ProjectId;
        var owner = workspace;
        var key = $"closed:rig-preview:{motion:N}";
        ProjectResource[]? resources = null;
        Guid original = default;
        bool Current() => project == ProjectId && assets.Model.Find(motion)?.Resource is { Missing: false };

        void Refresh()
        {
            if (!Current() || resources == Document.Resources && original == source())
            {
                return;
            }
            resources = Document.Resources;
            original = source();
            var rigs = resources.Where(r => !r.Missing && r.Extension == ".nvrig").ToArray();
            var picker = new ComboBox
            {
                ItemsSource = rigs.Select(r => r.Name).ToArray(),
                PlaceholderText = UiLanguage.Get("Missing")
            };
            var field = DraftReferencePicker(new(motion, nameof(RigAnimation.RigId), ["Rig"], original, false),
                picker, "RigPreview.Target", Current, index => rigs.ElementAtOrDefault(index)?.Id,
                id => _ = RunAsync(() => ResourceCommandAsync("Open", id)));
            field.Name = "RigPreviewTarget";
            control.SetChoices(rigs, original, field);
            var target = Guid.TryParse(owner.Recall(key, null), out var saved) && rigs.Any(r => r.Id == saved)
                ? saved : original;
            Switch(motion, target);
        }

        void Switch(Guid id, Guid rig)
        {
            if (id == motion && Current())
            {
                control.Select(rig, rig == original && Guid.TryParse(owner.Recall(key, null), out var saved) && saved != rig);
                preview(rig);
            }
        }

        control.Selected += rig =>
        {
            if (Current())
            {
                owner.Remember(key, rig == source() ? null : rig.ToString("N"));
                RigTargetChanged?.Invoke(motion, rig);
            }
        };
        control.AcceptDrop(area, row => Current() && assets.Model.Find(row.Id) == row);
        control.AttachedToVisualTree += (_, _) =>
        {
            RigTargetChanged += Switch;
            Changed += Refresh;
            Refresh();
        };
        control.DetachedFromVisualTree += (_, _) =>
        {
            RigTargetChanged -= Switch;
            Changed -= Refresh;
            resources = null;
        };
    }
}
