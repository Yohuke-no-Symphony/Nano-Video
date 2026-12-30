using Avalonia.Controls;
using Avalonia.VisualTree;
using PlacementMode = Avalonia.Controls.PlacementMode;
using Avalonia.Layout;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private Button AddComponentButton(Track track, Clip? clip)
    {
        var pin = buildingInspector;
        var document = Document;
        var owner = clip?.Id ?? track.Id;
        var selection = new TimelineSelection(track.Id, clip?.Id);

        void Commit(Action attach) => _ = RunAsync(() =>
        {
            // The flyout may already be open when a save or close starts.
            if (closing || Operations.IsEditingRestricted || !(pin?.Tool ?? MainInspector).Footer.IsEffectivelyEnabled)
            {
                return Task.CompletedTask;
            }
            if (!ReferenceEquals(Document, document) || !CanEditOwner(selection) ||
                pin is not null && !ResolvePinnedSelection(pin) ||
                pin is null && (SequenceEditor.Selection.TrackId != track.Id || SequenceEditor.Selection.ClipId != clip?.Id ||
                    inspectedAssets.Length > 0 || selectedNode.HasValue || SequenceEditor.SelectedClips.Count > 1))
            {
                throw ReferenceChanged();
            }
            attach();
            return Task.CompletedTask;
        });

        void Attach(EffectInstance instance) => Commit(() =>
        {
            SequenceEditor.Commit(sequence => ClipComponents.Attach(sequence, owner, instance));
            if (pin is null)
            {
                SequenceEditor.Select(new(track.Id, clip?.Id, instance.Id));
            }
            else
            {
                pin.Selection = new(track.Id, clip?.Id, instance.Id);
            }
            ShowComponent(instance.Id, pin);
        });

        IEnumerable<ComponentChoice> Choices()
        {
            foreach (var descriptor in ComponentCatalog.All)
            {
                var enabled = clip is null ? descriptor.CanAttach(track) : descriptor.CanAttach(clip);
                var group = descriptor.Role switch
                {
                    EffectRole.PositionMotion or EffectRole.TextMotion => "InspectorMotion",
                    EffectRole.ContentMaterial or EffectRole.MaterialEffect or EffectRole.ShaderGraph => "InspectorMaterials",
                    EffectRole.Entrance or EffectRole.Exit => "InspectorTransitions",
                    EffectRole.ScriptMachine or EffectRole.PropertyGraph => "InspectorLogic",
                    _ => "Panel.Effects"
                };
                yield return new("Add" + descriptor.Role, [UiLanguage.Get(group), UiLanguage.Get(descriptor.LabelId)], "Effect",
                    () => Attach(descriptor.Create(Guid.NewGuid())), enabled ? null : UiLanguage.Get("ComponentConflict"));
            }
            if (clip is { HasPicture: true })
            {
                yield return new("AddMask", [UiLanguage.Get("Panel.Effects"), UiLanguage.Get("ComponentMask")], "Region", () =>
                    Commit(() =>
                    {
                        SequenceEditor.Commit(s => TimelineProperties.ChangeClip(s, clip.Id,
                            current => LayerClips.SetMask(document, current, true)));
                        var card = (pin?.Fields ?? mainProperties).Children.OfType<InspectorCard>().Single(c => c.Slot == "Mask");
                        card.IsExpanded = true;
                        card.BringIntoView();
                    }), clip.Mask is null ? null : UiLanguage.Get("ComponentConflict"));
            }
            var rules = ScriptRules;
            foreach (var schema in CurrentComponents)
            {
                var path = schema.MenuPath.Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                yield return new(schema.TypeName, path.Length > 0 ? path : [schema.TypeName], "Code",
                    () => Commit(() => AttachComponent(schema.ScriptId, selection, pin)),
                    EditableScript(schema.ScriptId) is { Missing: false }
                        ? rules.AttachmentError(document.Sequence, owner, schema.ScriptId)
                        : UiLanguage.Get("ScriptComponentMissing"), schema.Path);
            }
        }
        var browser = new ComponentBrowser(() => Choices().ToArray());
        var popup = new Flyout { Content = browser, Placement = PlacementMode.Top };
        popup.Opening += (_, _) => browser.Open();
        browser.Close += popup.Hide;
        return new Button
        {
            Name = "ComponentAdd", Tag = selection, Content = WorkbenchIcon.Caption("Plus", UiLanguage.Resource("ComponentAdd")),
            Margin = new(12, 6, 12, 10), HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center, IsEnabled = CanEditOwner(selection), Flyout = popup
        };
    }
}
