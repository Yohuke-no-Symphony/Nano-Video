using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Layout;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Variants;
using NanoVideo.Desktop.Workbench;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    internal async Task RecoverVariantAsync(Guid id)
    {
        if (File is not { } file)
        {
            return;
        }
        var before = TimelineFiles.Capture(file.Document);
        var current = before.Timelines.Single(t => t.Id == id);
        if (current.Variant?.Unmatched is not { Length: > 0 } edits)
        {
            return;
        }
        var changes = new ComboBox
        {
            Name = "RetainedEdits", ItemsSource = edits.Select(EditName).ToArray(),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var targets = new ComboBox { Name = "RetainedTargets", HorizontalAlignment = HorizontalAlignment.Stretch };
        var actions = Row();
        var dialog = Dialog(UiLanguage.Get("VariantRecover").TrimEnd('…'), Column(Label(current.Name, 15), changes,
            Label(UiLanguage.Resource("VariantTarget")), targets, actions), 450);
        actions.Children.AddRange([Button(UiLanguage.Resource("Restore"), () => dialog.Close(true), true),
            Button(UiLanguage.Resource("Cancel"), () => dialog.Close(false))]);
        changes.SelectionChanged += (_, _) =>
        {
            var entries = new List<VariantTarget> { new(Guid.Empty, UiLanguage.Get("VariantOriginalTarget")) };
            entries.AddRange(CompositionVariants.RecoveryTargets(current, edits[changes.SelectedIndex])
                .Select(item => new VariantTarget(item.Key, item.Value)));
            targets.ItemsSource = entries;
            targets.SelectedIndex = 0;
        };
        changes.SelectedIndex = 0;
        if (await dialog.ShowDialog<bool>(Window) && targets.SelectedItem is VariantTarget target)
        {
            CheckVariantFile(file);
            var next = CompositionVariants.Recover(before, id, edits[changes.SelectedIndex].Id,
                target.Id == Guid.Empty ? null : target.Id);
            ApplyStructure(before, next, "VariantRecover");
        }
    }

    private static string EditName(VariantEdit edit)
    {
        using var local = JsonDocument.Parse(edit.Local);
        var label = local.RootElement.ValueKind == JsonValueKind.Object &&
            local.RootElement.TryGetProperty("Name", out var title) ? title.ToString() : edit.Path.Split('/').Last();
        return $"{label}   ·   {edit.BaseVersion[..Math.Min(10, edit.BaseVersion.Length)]}";
    }
}
