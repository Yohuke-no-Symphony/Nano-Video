using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private void InspectMaterialSlot(Track track, EffectInstance effect, MaterialInstance material)
    {
        var inspector = buildingInspector?.Fields ?? mainProperties;
        InspectorRow line;
        if (effect.Role is EffectRole.ContentMaterial or EffectRole.MaterialEffect or EffectRole.VisualEffect)
        {
            line = MaterialSlot(effect.Id, nameof(MaterialInstance.MaterialId),
                effect.Role == EffectRole.VisualEffect ? "ComponentMaterial" : "InspectorMaterial");
        }
        else
        {
            var field = new AssetReferenceField(effect.Id, nameof(MaterialInstance.MaterialId), ["Material"], material.MaterialId, false)
            {
                Locked = TimelineProperties.IsLocked(Document.Sequence, track)
            };
            var choices = Document.Resources.Where(item => !item.Missing && item.Extension == ".nvmat");
            line = new InspectorRow(UiLanguage.Resource("ProjectMaterial"),
                ReferencePicker(field, choices.Select(item => ((Guid?)item.Id, item.Name)).ToArray(),
                    material.MaterialId, "InspectorMaterial"));
        }
        var locate = WorkbenchIcon.Button("Reveal", "MaterialShowInstance", () =>
        {
            if (!line.IsAttachedToVisualTree() ||
                inspector.Children.OfType<MaterialInstanceCard>().FirstOrDefault(c => c.EffectId == effect.Id) is not { } card)
            {
                return;
            }
            card.IsExpanded = true;
            Dispatcher.UIThread.Post(() =>
            {
                if (card.IsAttachedToVisualTree())
                {
                    card.BringIntoView(new(0, 0, card.Bounds.Width, 48));
                }
            }, DispatcherPriority.Loaded);
        });
        locate.Name = "MaterialShowInstance";
        line.AddAction(locate);
        effects.Children.Add(line);
    }

    private void InspectMaterialCards(Track track, Clip? clip, bool defer)
    {
        var bound = InspectorEffects(track, clip).Where(e => e.Material is not null && !e.MissingDependency)
            .ToDictionary(e => e.Id);
        if (bound.Count == 0)
        {
            return;
        }
        var ordered = properties.Children.OfType<InspectorCard>()
            .Where(card => card.Slot == "Effect" && bound.ContainsKey(card.Id))
            .Select(card => bound[card.Id]).ToArray();
        if (ordered.Any(effect => Document.Resources.Any(r => r.Id == effect.Material!.MaterialId && !r.Missing)))
        {
            ShowCompositionPreview();
        }
        var totals = ordered.CountBy(e => e.Role).ToDictionary();
        Dictionary<EffectRole, int> indices = [];
        foreach (var effect in ordered)
        {
            var index = indices[effect.Role] = indices.GetValueOrDefault(effect.Role) + 1;
            var label = ComponentCatalog.Get(effect.Role).LabelId;
            var suffix = totals[effect.Role] > 1 ? $" {index}" : "";
            var owner = new UiLabel(() => UiLanguage.Get(label) + suffix);
            AddMaterialCard(track, clip, effect, owner, defer);
        }
    }

    private void AddMaterialCard(Track track, Clip? clip, EffectInstance effect, UiLabel owner, bool defer)
    {
        var pin = buildingInspector;
        var state = pin?.Collapsed ?? collapsedCards;
        var key = (effect.Id, "Material");
        var document = Document;
        var id = effect.Material!.MaterialId;
        var resource = document.Resources.FirstOrDefault(r => r.Id == id && r.Extension == ".nvmat");
        var editable = !TimelineProperties.IsLocked(document.Sequence, track);
        var menu = new InspectorMenu("MaterialInstanceMenu");
        HashSet<string>? overrides = null;

        MenuItem ActionItem(string icon, string name, Action execute, bool enabled)
        {
            var item = menu.Add(icon, name, () =>
            {
                if (enabled && !closing && !Operations.IsEditingRestricted && ReferenceEquals(document, Document) &&
                    (pin is null || ResolvePinnedSelection(pin)))
                {
                    execute();
                }
            });
            item.IsEnabled = enabled;
            return item;
        }

        void Update(Func<EffectInstance, EffectInstance> edit) =>
            SequenceEditor.Commit(s => TimelineProperties.ChangeEffect(s, effect.Id, edit));

        ActionItem("Edit", "MaterialEditShared", () => _ = RunAsync(() => ResourceCommandAsync("Open", id)),
            resource is { Missing: false });
        ActionItem("Reveal", "MaterialLocateAsset", () => LocateAsset(id), assets.Model.Find(id) is not null);
        var follow = ActionItem("Refresh", "MaterialFollowAll", () =>
        {
            if (overrides is { Count: > 0 } names)
            {
                Update(e => names.Aggregate(e, MaterialEdits.FollowShared));
            }
        }, editable);
        follow.IsEnabled = false;
        UiLanguage.Bind(follow, ToolTip.TipProperty, "MaterialKeepKeys");
        if (effect.Role != EffectRole.VisualEffect && !ComponentCatalog.Get(effect.Role).DisallowMultiple &&
            (clip?.Effects ?? track.Effects).Any(e => e.Id == effect.Id))
        {
            ActionItem("Copy", "MaterialDuplicate", () =>
                SequenceEditor.Commit(s => TimelineProperties.ChangeEffects(s, clip?.Id ?? track.Id,
                    list => [.. list, MaterialEdits.Duplicate(effect)])), editable);
        }
        ((MenuFlyout)menu.Trigger.Flyout!).Opening += (_, _) =>
        {
            // Allow restoring overrides from a collapsed menu without creating an editor.
            if (overrides is null && editable && ReferenceEquals(document, Document))
            {
                Populate(null);
            }
        };
        UiLabel title = resource is null ? UiLanguage.Resource("SequenceMissing") : resource.Name;
        properties.Children.Add(new MaterialInstanceCard(effect.Id, title, owner, !state.Contains(key), menu,
            Populate, expanded =>
            {
                if (expanded)
                {
                    state.Remove(key);
                }
                else
                {
                    state.Add(key);
                }
            }, defer));

        void Populate(StackPanel? panel)
        {
            if (resource is not { Missing: false })
            {
                panel?.Children.Add(InspectorRow.Description(UiLanguage.Resource("SequenceMissing")));
                return;
            }
            var previous = buildingInspector;
            buildingInspector = pin;
            try
            {
                var asset = ReadMaterial(resource);
                if (panel is not null)
                {
                    panel.Children.Add(MaterialShaderRow(resource, asset, instance: true, locked: !editable));
                }
                using var program = LoadMaterial(document, asset);
                var parameters = new MaterialParameterSet(asset, program, effect,
                    name => SequenceEditor.TryGraphInput(effect, name, out _));
                overrides = parameters.Overrides;
                follow.IsEnabled = editable && overrides.Count != 0;
                if (panel is not null)
                {
                    MaterialFields(asset, program, panel,
                        (property, next) => Update(e => MaterialEdits.Override(e, property, next)),
                        property => Update(e => MaterialEdits.FollowShared(e, property.Name)),
                        (setting, target) => Update(e => setting.Change(e, target)),
                        new(track, 0, 0, false, clip, effect), parameters);
                }
            }
            catch (Exception error) when (error is JsonException or InvalidDataException or ArgumentException or
                InvalidOperationException or IOException)
            {
                panel?.Children.Add(new TextBlock { Text = error.Message, TextWrapping = TextWrapping.Wrap });
            }
            finally
            {
                buildingInspector = previous;
            }
        }
    }
}
