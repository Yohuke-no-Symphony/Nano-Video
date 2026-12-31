using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Threading;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rigs;
using NanoVideo.Desktop.Startup;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;
using NanoVideo.Pipeline;
using SkiaSharp;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly Dictionary<Guid, RigEditorViewModel> rigEditors = [];
    private readonly Dictionary<Guid, RigAsset> closingRigs = [];
    private bool rigClosePrompt;
    private bool HasRigDraft => rigEditors.Values.Any(editor => editor.Dirty &&
        (!closing || !ReferenceEquals(editor.Draft, closingRigs.GetValueOrDefault(editor.Draft.Id)))) ||
        motionEditors.Values.Any(editor => editor.Dirty &&
            (!closing || !ReferenceEquals(editor.Draft, closingMotions.GetValueOrDefault(editor.Draft.Id))));

    internal IReadOnlyDictionary<Guid, RigEditorViewModel> RigEditors => rigEditors;

    private static string RigKey(Guid id) => "rig:" + id.ToString("N");

    private void RememberRigViews(EditorWorkspace owner)
    {
        foreach (var (id, model) in rigEditors)
        {
            owner.Remember(RigKey(id), RigEditorState.Capture(model));
        }
        foreach (var (id, model) in motionEditors)
        {
            owner.Remember(MotionKey(id), RigAnimatorState.Capture(model));
        }
    }

    private void InitializeRigs()
    {
        void Clear()
        {
            closingRigs.Clear();
            closingMotions.Clear();
            foreach (var id in motionEditors.Keys.ToArray())
            {
                Window.Workbench.CloseEditor(MotionKey(id), force: true);
            }
            foreach (var id in rigEditors.Keys.ToArray())
            {
                Window.Workbench.CloseEditor(RigKey(id), force: true);
            }
        }
        Window.Closed += (_, _) => Clear();
        Opened += () =>
        {
            Clear();
            var ids = Window.Workbench.SavedEditors.ToHashSet();
            foreach (var resource in Document.Resources.Where(r => r.Extension == ".nvrig" && !r.Missing &&
                ids.Contains(RigKey(r.Id))))
            {
                _ = RunAsync(() => ResourceCommandAsync("Open", resource.Id));
            }
            foreach (var resource in Document.Resources.Where(r => RigResources.IsMotion(r) && !r.Missing &&
                ids.Contains(MotionKey(r.Id))))
            {
                _ = RunAsync(() => ResourceCommandAsync("EditMotion", resource.Id));
            }
            if (rigEditors.Count > 0 || motionEditors.Count > 0)
            {
                Window.Workbench.RestoreEditors();
            }
        };
    }

    private void AddRigMenu(List<(string Path, Action Focus, Action? Create)> commands)
    {
        commands.Add((UiLanguage.Get("Rig.Title"), () => _ = RunAsync(async () =>
        {
            var target = Document.Resources.FirstOrDefault(r => r.Id == ActiveAssetId && r.Extension == ".nvrig")
                ?? Document.Resources.FirstOrDefault(r => r.Extension == ".nvrig" && !r.Missing);
            if (target is not null)
            {
                OpenRig(target);
            }
            else
            {
                await ResourceCommandAsync("NewRig", null);
            }
        }), () => _ = RunAsync(() => ResourceCommandAsync("NewRig", null))));
        commands.Add((UiLanguage.Get("RigAnimator.Title"), () => _ = RunAsync(async () =>
        {
            var selected = Document.Resources.FirstOrDefault(r => r.Id == ActiveAssetId && RigResources.IsMotion(r) && !r.Missing)
                ?? Document.Resources.FirstOrDefault(r => RigResources.IsAnimator(r) && !r.Missing);
            if (selected is not null)
            {
                OpenRigAnimator(selected);
            }
            else
            {
                await CreateRigMotionAsync(null, true);
            }
        }), () => _ = RunAsync(() => CreateRigMotionAsync(null, true))));
    }

    private void CreateRig()
    {
        var width = Document.Width;
        var height = Document.Height;
        var resource = CreateResource(UiLanguage.Get("Rig.New"), ".nvrig", id =>
            JsonSerializer.Serialize(new RigAsset(id, width, height)
            {
                Bones = [new(Guid.NewGuid(), UiLanguage.Get("Rig.Bone"), new(width / 2d, height / 2d), width / 8d)]
            }, resourceJson));
        OpenRig(resource);
    }

    private void PreviewRigResource(ProjectResource resource)
    {
        var pose = resource.Extension == ".nvpose" ? RigResources.Read<RigPose>(resource) : null;
        var animation = pose is null ? RigResources.Read<RigAnimation>(resource) : null;
        var id = pose?.RigId ?? animation!.RigId;
        var source = Document.Resources.FirstOrDefault(r => r.Id == id && !r.Missing) ?? throw RigBinding.Invalid(id);
        OpenRig(source);
        rigEditors[id].PreviewResource(resource, pose, animation);
    }

    internal void OpenRig(ProjectResource resource)
    {
        var id = resource.Id;
        var key = RigKey(id);
        var title = RigEditorTitle(resource);
        var project = ProjectId;
        var owner = workspace;
        var saving = false;
        Window.Workbench.OpenEditor(key, title, () =>
        {
            var asset = RigResources.Read<RigAsset>(resource);
            var model = new RigEditorViewModel(asset,
                () => Document.Assets.Where(image => image.Kind == AssetKind.Image).ToArray(), Image, Apply,
                motion => _ = RunAsync(() => ResourceCommandAsync("EditMotion", motion)));
            model.ShowFileExtensions = host.Settings.ShowFileExtensions;
            RigEditorState.Restore(model, owner.Recall(key, "closed:" + key));
            rigEditors.Add(id, model);
            Changed += Refresh;
            var view = new RigEditorWindow { DataContext = model };
            view.ConnectImageField(picker => DraftReferencePicker(
                new(id, nameof(RigSlot.ImageId), ["Image"], null, false), picker, "RigEditor.Image",
                () => !model.IsDisposed && rigEditors.GetValueOrDefault(id) == model,
                index => model.Images.ElementAtOrDefault(index)?.Id, imageId =>
                {
                    if (assets.Model.Find(imageId) is { Missing: false } row)
                    {
                        assets.Model.Activate(row);
                    }
                }));
            return view;
        }, () =>
        {
            if (!rigEditors.TryGetValue(id, out var vm) || !vm.Dirty)
            {
                return true;
            }
            if (!rigClosePrompt)
            {
                rigClosePrompt = true;
                Dispatcher.UIThread.Post(() => _ = RunAsync(async () =>
                {
                    try
                    {
                        if (await ResolveRigAsync(vm, Window) && project == ProjectId)
                        {
                            Window.Workbench.CloseEditor(key, force: true);
                        }
                    }
                    finally
                    {
                        rigClosePrompt = false;
                    }
                }));
            }
            return false;
        }, () =>
        {
            Changed -= Refresh;
            if (rigEditors.Remove(id, out var vm))
            {
                owner.Remember(key, null);
                owner.Remember("closed:" + key, RigEditorState.Capture(vm));
                vm.Dispose();
            }
        });

        void Refresh()
        {
            if (project != ProjectId || saving || !rigEditors.TryGetValue(id, out var vm))
            {
                return;
            }
            var current = Document.Resources.FirstOrDefault(r => r.Id == id && !r.Missing);
            if (current?.Source == resource.Source)
            {
                vm.RefreshPreview(Document);
                return;
            }
            if (vm.Dirty || current is null)
            {
                vm.Status = UiLanguage.Get("InspectorReferenceGone");
                return;
            }
            try
            {
                vm.Reload(RigResources.Read<RigAsset>(current));
                resource = current;
            }
            catch (InvalidDataException ex)
            {
                vm.Status = ex.Message;
            }
        }

        SKImage Image(Guid imageId)
        {
            var image = Document.Assets.FirstOrDefault(a => a.Id == imageId && a.Kind == AssetKind.Image);
            if (File is null || image is null)
            {
                throw RigBinding.Invalid(imageId);
            }
            return ImportedImage.ReadTextureAsync(File.CacheProjectDirectory, AssetCatalog.ResolvePlayback(File, image),
                image.ImportSettings ?? new(), CancellationToken.None).GetAwaiter().GetResult();
        }

        async Task<bool> Apply(RigAsset draft)
        {
            if (project != ProjectId || Operations.IsEditingRestricted)
            {
                return false;
            }
            var revision = Revision;
            var affectedClips = TimelineFiles.Capture(Document).Timelines.SelectMany(t => t.Sequence.Tracks
                .SelectMany(track => track.Clips.Where(c => c.Rig?.RigId == id ||
                    c.SuspendedRigs?.Any(r => r.Instance.RigId == id) == true)
                    .Select(c => (Title: $"{t.Name} · {track.Name} · {c.Name}", Clip: c)))).ToArray();
            var binding = new RigBinding(draft);
            CheckRemovedRigChannels(Document, resource, binding, affectedClips);
            foreach (var (_, clip) in affectedClips)
            {
                if (clip.Rig is { } rig && rig.RigId == id)
                {
                    var state = new RigPlayback(Document, rig, binding);
                    _ = state.Evaluate(LayerChannels.At(clip, 0).Rig!, clip.SourceIn);
                }
            }
            var affected = affectedClips.Select(item => item.Title).ToArray();
            if (affected.Length > 0 && await Choose(Window, title,
                UiLanguage.Format("Rig.Affected", affected.Length, string.Join(Environment.NewLine, affected)),
                UiLanguage.Get("Apply"), UiLanguage.Get("Cancel")) != 1)
            {
                return false;
            }
            if (revision != Revision || project != ProjectId ||
                Document.Resources.FirstOrDefault(r => r.Id == id) is not { } current || current.Source != resource.Source)
            {
                throw ReferenceChanged();
            }
            if (draft.Images().Except(Document.Assets.Where(a => a.Kind == AssetKind.Image).Select(a => a.Id)).Any())
            {
                throw RigBinding.Invalid(resource.Name);
            }
            saving = true;
            try
            {
                SaveResource(current with { Source = JsonSerializer.Serialize(draft, resourceJson) });
                resource = Document.Resources.Single(r => r.Id == id);
                return true;
            }
            finally
            {
                saving = false;
            }
        }
    }

    private static void CheckRemovedRigChannels(ProjectDocument document, ProjectResource original,
        RigBinding draft, IEnumerable<(string Title, Clip Clip)> users)
    {
        var removed = RigChannels.Defaults(RigResources.Read<RigAsset>(original)).Keys
            .Except(draft.Bind.Values.Keys).ToHashSet();
        if (removed.Count == 0)
        {
            return;
        }

        void Check(string name, IEnumerable<string> channels)
        {
            if (channels.FirstOrDefault(removed.Contains) is { } channel)
            {
                throw RigBinding.Invalid($"{name} · {channel}");
            }
        }

        // Standalone poses and motions must still be reusable even when no clip currently plays them.
        Dictionary<Guid, string[]> foreignChannels = [];
        foreach (var resource in document.Resources.Where(r => !r.Missing && (r.Extension == ".nvpose" || RigResources.IsMotion(r))))
        {
            Guid source;
            string[] channels;
            try
            {
                if (resource.Extension == ".nvpose")
                {
                    var pose = RigResources.Read<RigPose>(resource);
                    source = pose.RigId;
                    channels = [.. pose.Values.Keys];
                }
                else
                {
                    var motion = RigMotionDraft.Read(resource);
                    source = motion.RigId;
                    channels = motion.Channels(document).ToArray();
                }
            }
            catch (InvalidDataException)
            {
                // An unreadable, unrelated resource cannot identify a dependency on this binding.
                continue;
            }
            if (source == original.Id)
            {
                Check(resource.Name, channels);
            }
            else
            {
                foreignChannels[resource.Id] = channels;
            }
        }

        foreach (var (title, clip) in users)
        {
            if (clip.Rig?.RigId == original.Id)
            {
                Check(title, clip.Drivers.Keys.Concat(clip.Bakes.Keys));
            }
            foreach (var saved in clip.SuspendedRigs ?? [])
            {
                if (saved.Instance.RigId != original.Id)
                {
                    continue;
                }
                Check(title, saved.Instance.Overrides.Keys.Concat(saved.Curves.Select(c => c.Property))
                    .Concat(saved.Drivers.Keys).Concat(saved.Bakes.Keys));
                foreach (var id in saved.Instance.References())
                {
                    if (foreignChannels.TryGetValue(id, out var channels))
                    {
                        Check(title, channels.Where(RigChannels.IsChannel)
                            .Select(key => RigChannels.Map(key, saved.Instance.Mapping)));
                    }
                }
            }
        }
    }

    private async Task<bool> ResolveRigAsync(RigEditorViewModel vm, Window owner, bool deferDiscard = false)
    {
        switch (await Choose(owner, UiLanguage.Get("Rig.Title"), UiLanguage.Get("Rig.Close"),
            UiLanguage.Get("Apply"), UiLanguage.Get("Discard"), UiLanguage.Get("Cancel")))
        {
            case 1:
                await vm.ApplyAsync();
                return !vm.Dirty;
            case 2:
                if (deferDiscard)
                {
                    // A later project or window prompt can still veto the close.
                    closingRigs[vm.Draft.Id] = vm.Draft;
                }
                else
                {
                    vm.Discard();
                }
                return true;
            default:
                return false;
        }
    }

    private async Task<bool> PrepareRigCloseAsync(UnsavedPolicy policy, Window owner)
    {
        closingRigs.Clear();
        closingMotions.Clear();
        foreach (var editor in rigEditors.Values.Where(e => e.Dirty).ToArray())
        {
            if (policy == UnsavedPolicy.Discard)
            {
                closingRigs[editor.Draft.Id] = editor.Draft;
            }
            else if (policy != UnsavedPolicy.Ask || !await ResolveRigAsync(editor, owner, deferDiscard: true))
            {
                closingRigs.Clear();
                return false;
            }
        }
        return await PrepareMotionCloseAsync(policy, owner);
    }

    private void InspectSuspendedRigs(Clip clip, bool locked, Action<RigContent> replace)
    {
        var document = Document;
        foreach (var saved in clip.SuspendedRigs ?? [])
        {
            var resource = document.Resources.FirstOrDefault(r => r.Id == saved.Instance.RigId && !r.Missing);
            var model = new RigRecoveryViewModel(resource?.Name ?? saved.Instance.RigId.ToString(), resource is not null,
                () => replace(new() { Instance = saved.Instance }), () =>
                {
                    if (!locked && ReferenceEquals(document, Document))
                    {
                        var keep = clip.SuspendedRigs!.Where(r => r != saved).ToArray();
                        SequenceEditor.Commit(s => TimelineProperties.ChangeClip(s, clip.Id,
                            c => c with { SuspendedRigs = keep.Length > 0 ? keep : null }));
                    }
                });
            properties.Children.Add(new RigRecovery { DataContext = model, Tag = saved, IsEnabled = !locked });
        }
    }

    private void AddRigContentMenu(InspectorCard card, Clip clip, bool editable)
    {
        if (clip.Rig is not { } rig)
        {
            return;
        }
        var available = Document.Resources.Any(resource => resource.Id == rig.RigId && !resource.Missing);
        AddInspectorMenu(card, "RigPose", "Rig.StorePose", () => _ = RunAsync(() => CaptureRig(clip.Id, false)),
            editable && available);
        var hasChannels = rig.Overrides.Count != 0 || clip.Curves.Any(curve => RigChannels.IsChannel(curve.Property));
        var extract = AddInspectorMenu(card, "RigAnimation", "Rig.Extract", () => _ = RunAsync(() => CaptureRig(clip.Id, true)),
            editable && available && hasChannels);
        if (!hasChannels)
        {
            ToolTip.SetTip(extract, UiLanguage.Get("Rig.NoCurves"));
            ToolTip.SetShowOnDisabled(extract, true);
        }
    }

    private AssetReferencePicker RigReference(Clip clip, RigInstance instance, bool pose, bool locked)
    {
        var document = Document;
        var selected = pose ? instance.PoseId : instance.AnimationId;
        var target = new AssetReferenceField(clip.Id, pose ? nameof(RigInstance.PoseId) : nameof(RigInstance.AnimationId),
            pose ? ["RigPose"] : ["RigAnimation", "RigAnimator"], selected, true) { Locked = locked };
        var choices = new List<(Guid? Id, string Name)> { (null, UiLanguage.Get("ComponentAssetEmpty")) };
        foreach (var resource in document.Resources)
        {
            if (!resource.Missing && (pose ? resource.Extension == ".nvpose" : RigResources.IsMotion(resource)))
            {
                choices.Add((resource.Id, resource.Name));
            }
        }
        if (selected is { } missing && choices.All(option => option.Id != missing))
        {
            var name = document.Resources.FirstOrDefault(r => r.Id == missing)?.Name ?? missing.ToString();
            choices.Add((missing, $"{UiLanguage.Get("Missing")} · {name}"));
        }
        var initial = choices.FindIndex(choice => choice.Id == selected);
        AssetReferencePicker field = null!;
        field = ReferencePicker(target, [.. choices], selected, pose ? "RigPose" : "RigMotion",
            id => _ = RunAsync(() => AssignAsync(id)));
        return field;

        async Task AssignAsync(Guid? id)
        {
            field.IsEnabled = false;
            try
            {
                await BindRigResourceAsync(clip.Id, id, pose);
            }
            finally
            {
                // A cancelled mapping or invalid draft must leave the original selection visible.
                if (ReferenceEquals(Document, document))
                {
                    field.Picker.SelectedIndex = initial;
                    field.IsEnabled = !locked;
                }
            }
        }
    }

    private void InspectRig(Track track, Clip clip, RigInstance instance, bool locked)
    {
        var resource = Document.Resources.FirstOrDefault(r => r.Id == instance.RigId && !r.Missing);
        if (resource is null)
        {
            properties.Children.Add(InspectorRow.Description(UiLanguage.Resource("Rig.Invalid", instance.RigId)));
            return;
        }
        RigAsset asset;
        try
        {
            asset = new RigBinding(RigResources.Read<RigAsset>(resource)).Asset;
        }
        catch (InvalidDataException ex)
        {
            properties.Children.Add(InspectorRow.Description(ex.Message));
            return;
        }
        var panel = new RigInspector(RigReference(clip, instance, true, locked),
            RigReference(clip, instance, false, locked));
        var channels = SequenceEditor.RigRows(clip).ToArray();
        var active = Math.Max(0, Array.FindIndex(channels, c => c.Key == SequenceEditor.Selection.Property));
        void ShowChannel(int index)
        {
            panel.Fields.Children.Clear();
            if ((uint)index < channels.Length)
            {
                var field = channels[index];
                InspectChannel(new(track, 0, 0, locked, clip, Property: field.Key),
                    UiLanguage.Resource("Rig." + field.Key[37..]), panel.Fields);
            }
        }
        var vm = new RigInspectorViewModel(instance, SequenceEditor.KeyRigOnDrag,
            value => SequenceEditor.KeyRigOnDrag = value,
            enabled => SequenceEditor.Commit(s => TimelineProperties.ChangeClip(s, clip.Id, c =>
                c with { Rig = c.Rig! with { Loop = enabled } })),
            channels.Select(c => c.Label).ToArray(), active, ShowChannel);
        ShowChannel(active);
        panel.DataContext = vm;
        panel.IsEnabled = !locked;
        properties.Children.Add(panel);
        InspectRigParameters(clip, instance, locked);
        foreach (var ik in asset.Constraints)
        {
            var key = RigChannels.Target(ik.Id);
            var row = new NanoVideo.Desktop.Timeline.TimelineRow(track, 0, 0, locked, clip, Property: key);
            Vector2 Sample() => row.Curve?.EvaluateVector(Math.Max(0, SequenceEditor.Now - clip.Start))
                ?? SequenceEditor.VectorChannel(row)?.Vector ?? ik.Target;
            var control = new RigTargetViewModel(row, SequenceEditor, ik.Name, Sample());
            var target = new RigTarget { DataContext = control, IsEnabled = !locked };
            FollowPlayhead(target, () => control.Value = Sample());
            properties.Children.Add(target);
        }
    }

    private Task CaptureRig(Guid clipId, bool animation)
    {
        var clip = Document.Sequence.Tracks.SelectMany(t => t.Clips).Single(c => c.Id == clipId);
        var rig = clip.Rig ?? throw ReferenceChanged();
        if (!animation)
        {
            var local = Math.Clamp(SequenceEditor.Now - clip.Start, 0, clip.Duration);
            var snapshot = LayerChannels.At(clip, local).Rig!;
            var frame = new RigPlayback(Document, rig).Evaluate(snapshot, clip.SourceTime(clip.Start + local));
            CreateResource(UiLanguage.Get("Rig.Pose"), ".nvpose",
                id => JsonSerializer.Serialize(new RigPose(id, rig.RigId, frame.Values), resourceJson));
        }
        else
        {
            var curves = clip.Curves.Where(c => RigChannels.IsChannel(c.Property)).ToList();
            foreach (var (key, value) in rig.Overrides.Where(p => curves.All(c => c.Property != p.Key)))
            {
                curves.Add(new(key, [Keyframe.FromValue(0, value)]));
            }
            if (curves.Count == 0)
            {
                throw new InvalidOperationException(UiLanguage.Get("Rig.NoCurves"));
            }
            CreateResource(UiLanguage.Get("Rig.Motion"), ".nvanim",
                id => RigResources.Write(new RigAnimation(id, rig.RigId, clip.Duration, [.. curves])));
        }
        return Task.CompletedTask;
    }

    private async Task BindRigResourceAsync(Guid clipId, Guid? resourceId, bool pose)
    {
        var source = Document;
        var clip = source.Sequence.Tracks.SelectMany(t => t.Clips).Single(c => c.Id == clipId);
        var instance = clip.Rig ?? throw ReferenceChanged();
        var next = pose ? instance with { PoseId = resourceId } : instance with
        {
            AnimationId = resourceId,
            Parameters = resourceId == instance.AnimationId ? instance.Parameters : []
        };
        if (resourceId is { } id)
        {
            var snapshot = pose ? RigResources.Get<RigPose>(source, id) : null;
            var animation = pose ? null : RigMotionDraft.Read(source.Resources.FirstOrDefault(r => r.Id == id)
                ?? throw RigBinding.Invalid(id));
            var from = snapshot?.RigId ?? animation!.RigId;
            if (from != instance.RigId)
            {
                var origin = RigResources.Get<RigAsset>(source, from);
                var target = RigResources.Get<RigAsset>(source, instance.RigId);
                var properties = snapshot?.Values.Keys.AsEnumerable() ?? animation!.Channels(source);
                var review = new RigMappingViewModel(origin, target, properties, instance.Mapping);
                if (!await new RigMappingDialog(review).ShowDialog<bool>(Window))
                {
                    return;
                }
                next = next with { Mapping = review.Commit(instance.Mapping) };
            }
        }
        if (!ReferenceEquals(source, Document))
        {
            throw ReferenceChanged();
        }
        if (resourceId.HasValue)
        {
            // Each picker can repair its own reference while its sibling is still missing.
            _ = new RigPlayback(source, pose ? next with { AnimationId = null } : next with { PoseId = null });
        }
        SequenceEditor.Commit(s => TimelineProperties.ChangeClip(s, clipId, c => c with { Rig = next }));
    }
}
