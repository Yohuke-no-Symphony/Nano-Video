using Avalonia.Controls;
using Avalonia.VisualTree;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private AssetReferencePicker MusicReference(ScriptComponent component, ScriptPort port, PropertyDriver binding,
        DriverSource[] sources, Action<DriverSource?> set)
    {
        var original = Document;
        var project = ProjectId;
        var index = Array.FindIndex(sources, source => source.Matches(binding));
        var choices = sources.Select((source, i) => new AssetChoice(i, source.ControllerId, source.Label,
            Origin(source.ControllerId), "Note") { Type = "MusicOutput", Output = source.Output }).ToList();
        if (index < 0)
        {
            index = choices.Count;
            choices.Add(new(index, binding.ControllerId, UiLanguage.Get("MusicMissing"),
                $"{binding.ControllerId} · {binding.Output}", "Warning", false)
            {
                Type = "MusicOutput", Output = binding.Output
            });
        }
        choices.Add(new(choices.Count, null, UiLanguage.Get("ComponentManual"), "", "Edit")
        {
            Kind = AssetChoiceKind.Clear
        });
        var picker = new ComboBox
        {
            Name = "ComponentMusicSource", ItemsSource = choices.Select(choice => choice.Name).ToArray(), SelectedIndex = index
        };
        bool Current() => project == ProjectId && ReferenceEquals(Document, original) && picker.IsAttachedToVisualTree();
        MusicController? Controller(Guid? id) => original.Sequence.Controllers.FirstOrDefault(item => item.Id == id);
        string Origin(Guid? id)
        {
            var controller = Controller(id);
            if (controller?.AssetId is { } asset)
            {
                return assets.Model.Find(asset)?.FilePath ?? UiLanguage.Get("MusicMissing");
            }
            return controller?.TrackId is { } track
                ? original.Sequence.Tracks.FirstOrDefault(item => item.Id == track)?.Name ?? UiLanguage.Get("MusicMissing")
                : "";
        }
        void Ping()
        {
            if (!Current())
            {
                return;
            }
            var controller = Controller(binding.ControllerId);
            if (controller?.TrackId is { } track)
            {
                PingTimelineObject(track);
            }
            else if (controller?.AssetId is { } asset)
            {
                TryPingAsset(asset);
            }
        }
        var field = new AssetReferencePicker(picker, UiLanguage.Resource("ComponentMusic"), Current,
            (i, _) => choices[i], ["MusicOutput"], _ => UiLanguage.Get("PickerChooseOutput"), _ => false, Ping)
        {
            Name = "ComponentMusic", Tag = binding
        };
        field.EnablePreview(compact: true,
            details: LiveValue(component.Id, port.Id, true, choices[index].Name + Environment.NewLine));
        field.OpenRequested += () =>
        {
            if (Current())
            {
                _ = RunAsync(() => ManageMusicAsync(binding.ControllerId));
            }
        };
        picker.SelectionChanged += (_, _) =>
        {
            var selected = picker.SelectedIndex;
            if (selected == index || selected < 0)
            {
                return;
            }
            if (Current() && field.IsEffectivelyEnabled && choices[selected].Available)
            {
                set(selected < sources.Length ? sources[selected] : null);
            }
            if (ReferenceEquals(Document, original))
            {
                picker.SelectedIndex = index;
            }
        };
        return field;
    }
}
