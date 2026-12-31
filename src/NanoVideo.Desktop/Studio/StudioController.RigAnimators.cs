using Avalonia.Controls;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Rigs;
using NanoVideo.Desktop.Startup;
using NanoVideo.Desktop.Workbench;
using SkiaSharp;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly Dictionary<Guid, RigAnimatorViewModel> motionEditors = [];
    private readonly Dictionary<Guid, RigMotionDraft> closingMotions = [];

    internal IReadOnlyDictionary<Guid, RigAnimatorViewModel> MotionEditors => motionEditors;
    private static string MotionKey(Guid id) => "motion:" + id.ToString("N");

    private async Task CreateRigMotionAsync(Guid? context, bool controller)
    {
        var document = Document;
        var roles = document.Resources.Where(r => r.Extension == ".nvrig" && !r.Missing).ToArray();
        var selected = document.Resources.FirstOrDefault(r => r.Id == (context ?? ActiveAssetId) && !r.Missing);
        var motion = selected is not null && RigResources.IsAnimation(selected) ? RigResources.Read<RigAnimation>(selected) : null;
        var id = motion?.RigId ?? (selected?.Extension == ".nvrig" ? selected.Id :
            document.Sequence.Tracks.SelectMany(t => t.Clips).FirstOrDefault(c => c.Id == SequenceEditor.Selection.ClipId)?.Rig?.RigId);
        var role = roles.FirstOrDefault(r => r.Id == id);
        if (role is null && roles.Length == 1)
        {
            role = roles[0];
        }
        if (role is null)
        {
            if (roles.Length == 0)
            {
                throw new InvalidOperationException(UiLanguage.Get("RigAnimator.NeedRig"));
            }
            var choose = new PickerDialog(UiLanguage.Get("RigAnimator.PickRig"), roles.Select(r => r.Path).ToArray(), "Apply");
            if (!await choose.ShowDialog<bool>(Window) || choose.Picker.SelectedIndex < 0)
            {
                return;
            }
            role = roles[choose.Picker.SelectedIndex];
        }
        if (!ReferenceEquals(document, Document))
        {
            throw ReferenceChanged();
        }
        _ = new RigBinding(RigResources.Read<RigAsset>(role));
        ProjectResource NewAnimation() => CreateResource(UiLanguage.Get("Rig.Motion"), ".nvanim",
            key => RigResources.Write(new RigAnimation(key, role.Id, 1, [])), role.Id);
        if (!controller)
        {
            OpenRigAnimator(NewAnimation());
            return;
        }
        var action = motion is not null ? selected! : RigMotionDraft.Available(document, role.Id).FirstOrDefault() ?? NewAnimation();
        var clip = RigResources.Read<RigAnimation>(action);
        var layer = RigAnimatorViewModel.CreateLayer(1, action.Id);
        OpenRigAnimator(CreateResource(UiLanguage.Get("RigAnimator.Title"), ".nvcontroller",
            key => RigResources.Write(new RigAnimator(key, role.Id, clip.Duration > 0 ? clip.Duration : 1, [layer]))));
    }

    private string RigEditorTitle(ProjectResource resource, bool includeFile = false)
    {
        var key = resource.Extension == ".nvrig" ? "Rig.Title" :
            RigResources.IsAnimator(resource) ? "RigAnimator.Title" : "Rig.Motion";
        var title = UiLanguage.Get(key);
        return includeFile || RigResources.IsAnimation(resource)
            ? $"{title} · {AssetNames.Display(resource, host.Settings.ShowFileExtensions)}" : title;
    }

    private void RefreshRigFileNames()
    {
        foreach (var (id, vm) in motionEditors)
        {
            vm.ShowFileExtensions = host.Settings.ShowFileExtensions;
            RefreshTitle(id, MotionKey(id));
        }
        foreach (var (id, vm) in rigEditors)
        {
            vm.ShowFileExtensions = host.Settings.ShowFileExtensions;
            RefreshTitle(id, RigKey(id));
        }
        void RefreshTitle(Guid id, string key)
        {
            if (Window.Workbench.Editors.TryGetValue(key, out var editor) &&
                Document.Resources.FirstOrDefault(r => r.Id == id) is { } resource)
            {
                editor.Title = RigEditorTitle(resource);
            }
        }
    }

    private void OpenRigMask(ProjectResource mask)
    {
        if (assets.Model.Find(mask.Id) is { } row && MaskControllers(row).FirstOrDefault()?.Resource is { } resource)
        {
            OpenRigAnimator(resource);
            var editor = motionEditors[resource.Id];
            var layers = editor.Draft.Controller!.Layers;
            editor.LayerIndex = Array.FindIndex(layers, layer => layer.MaskId == mask.Id);
            editor.SelectLayer();
            editor.ShowMask = true;
            return;
        }
        SelectAssets([mask.Id]);
    }

    private void OpenRigAnimator(ProjectResource resource)
    {
        var id = resource.Id;
        var key = MotionKey(id);
        var project = ProjectId;
        var owner = workspace;
        OpenRigPanel(resource, key, () =>
        {
            var vm = new RigAnimatorViewModel(resource, () => Document, LoadRigImage, Save,
                (command, asset) => _ = RunAsync(() => ResourceCommandAsync(command, asset)), ResourceLog(resource));
            vm.ShowFileExtensions = host.Settings.ShowFileExtensions;
            vm.CreateMask = mask => CreateResource(UiLanguage.Get("Animator.Mask"), ".nvasset",
                key => RigResources.Write(mask with { Id = key }), id);
            vm.SaveTogether = changes =>
            {
                if (ProjectId != project || Operations.IsEditingRestricted)
                {
                    throw ReferenceChanged();
                }
                SaveResources(changes);
            };
            RigAnimatorState.Restore(vm, owner.Recall(key, "closed:" + key));
            motionEditors.Add(id, vm);
            Changed += Refresh;
            return vm.IsController
                ? new RigAnimatorWindow(vm, (picker, mask) => RigDraftReference(vm, picker, mask))
                : new RigActionView { DataContext = vm };
        }, () =>
        {
            Changed -= Refresh;
            if (motionEditors.Remove(id, out var vm))
            {
                owner.Remember(key, null);
                owner.Remember("closed:" + key, RigAnimatorState.Capture(vm));
                vm.Dispose();
            }
        });

        void Refresh()
        {
            if (ProjectId == project && motionEditors.TryGetValue(id, out var editor))
            {
                var previous = editor.DraftName;
                editor.Refresh();
                if (!editor.IsController && previous != editor.DraftName &&
                    Window.Workbench.Editors.TryGetValue(key, out var tab))
                {
                    tab.Title = $"{UiLanguage.Get("Rig.Motion")} · {editor.DraftName}";
                }
            }
        }

        void Save(ProjectResource current)
        {
            if (ProjectId != project || Operations.IsEditingRestricted)
            {
                throw ReferenceChanged();
            }
            SaveResource(current);
        }
    }

    private AssetReferencePicker RigDraftReference(RigAnimatorViewModel vm, ComboBox picker, bool mask)
    {
        var target = new AssetReferenceField(vm.Draft.Id,
            mask ? nameof(RigAnimationLayer.MaskId) : nameof(RigState.AnimationId),
            [mask ? "DataAsset" : "RigAnimation"], null, mask);
        return DraftReferencePicker(target, picker, mask ? "Animator.Mask" : "Rig.Motion",
            () => !vm.IsDisposed && motionEditors.GetValueOrDefault(vm.Draft.Id) == vm,
            index => vm.ReferenceChoices(mask).ElementAtOrDefault(index)?.Id,
            mask ? null : id => _ = RunAsync(() => ResourceCommandAsync("EditMotion", id)));
    }

    private SKImage LoadRigImage(Guid imageId)
    {
        var image = Document.Assets.FirstOrDefault(a => a.Id == imageId && a.Kind == AssetKind.Image);
        if (File is null || image is null)
        {
            throw RigBinding.Invalid(imageId);
        }
        return SKImage.FromEncodedData(AssetCatalog.Resolve(File, image)) ?? throw RigBinding.Invalid(image.Name);
    }

    private async Task<bool> ResolveMotionAsync(RigAnimatorViewModel vm, Window owner, bool deferDiscard = false)
    {
        var choice = await Choose(owner, UiLanguage.Get(vm.IsController ? "RigAnimator.Title" : "Rig.Motion"),
            UiLanguage.Format("RigAnimator.Close", Document.Resources.FirstOrDefault(r => r.Id == vm.Draft.Id)?.Name ?? vm.Draft.Id.ToString()),
            UiLanguage.Get("Save"), UiLanguage.Get("Discard"), UiLanguage.Get("Cancel"));
        if (choice == 1)
        {
            vm.Save();
            return !vm.Dirty;
        }
        if (choice == 2 && deferDiscard)
        {
            closingMotions[vm.Draft.Id] = vm.Draft;
        }
        return choice == 2;
    }

    private async Task<bool> PrepareMotionCloseAsync(UnsavedPolicy policy, Window owner)
    {
        foreach (var editor in motionEditors.Values.Where(e => e.Dirty).ToArray())
        {
            if (policy == UnsavedPolicy.Discard)
            {
                closingMotions[editor.Draft.Id] = editor.Draft;
            }
            else if (policy != UnsavedPolicy.Ask || !await ResolveMotionAsync(editor, owner, deferDiscard: true))
            {
                closingRigs.Clear();
                closingMotions.Clear();
                return false;
            }
        }
        return true;
    }
}
