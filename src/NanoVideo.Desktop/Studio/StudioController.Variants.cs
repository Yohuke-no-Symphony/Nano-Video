using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Variants;
using NanoVideo.Desktop.Workbench;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private async Task CreateVariantAsync(Guid sourceId)
    {
        if (File is null || !await CanDiscardCode())
        {
            return;
        }
        await RefreshVariantsAsync();
        var file = File;
        var source = TimelineFiles.Capture(Document).Timelines.Single(item => item.Id == sourceId);
        var folder = AssetDisk.Folder(Document, source.Path);
        var text = UiLanguage.Format("VariantName", source.Name);
        var initial = text;
        for (var i = 2; Document.Timelines.Any(t => t.Name == initial); i++)
        {
            initial = $"{text} {i}";
        }
        var model = new NameDialogViewModel { Text = initial };
        var body = new VariantCreateView(model, source);
        var dialog = Dialog(UiLanguage.Get("VariantCreate").TrimEnd('…'), body, 448);
        body.Create.Command = new RelayCommand(() => dialog.Close(true));
        body.Cancel.Command = new RelayCommand(() => dialog.Close(false));
        dialog.Opened += (_, _) =>
        {
            body.VariantName.Focus();
            body.VariantName.SelectAll();
        };
        if (!await dialog.ShowDialog<bool>(Window))
        {
            return;
        }
        CheckVariantFile(file);
        var title = model.Text?.Trim() ?? "";
        var directory = AssetFolders.RelativePath(Document, folder);
        var vertical = model.OptionEnabled;
        var next = await Operations.RunAsync("VariantCreate", context => Task.Run(async () =>
        {
            var token = context.CancellationToken;
            var created = await CompositionVariants.CreateAsync(file, sourceId, title, directory, token);
            if (vertical)
            {
                created = created with { Width = source.Height, Height = source.Width };
                await CompositionVariants.RememberValidAsync(file with { Document = created }, created.TimelineId, token);
            }
            return created;
        }, context.CancellationToken), canCancel: true);
        CheckVariantFile(file);
        await CommitStructureAsync(next, "VariantCreate");
        ActivateTimeline(TimelineFiles.Select(Document, next.TimelineId));
    }

    private async Task ChooseVariantAsync()
    {
        var items = Document.Timelines.Where(t => t.Variant is not null).ToArray();
        if (items.Length == 0)
        {
            await Choose(Window, UiLanguage.Get("VariantReview"), UiLanguage.Get("VariantNone"), UiLanguage.Get("Ok"));
            return;
        }
        var active = items.FirstOrDefault(t => t.Id == Document.TimelineId);
        if (active is not null || items.Length == 1)
        {
            await ReviewVariantAsync(active?.Id ?? items[0].Id);
            return;
        }
        var dialog = new PickerDialog(UiLanguage.Get("VariantChoose"), items.Select(t => t.Name).ToArray(), "VariantReview");
        if (await dialog.ShowDialog<bool>(Window))
        {
            await ReviewVariantAsync(items[dialog.Picker.SelectedIndex].Id);
        }
    }

    internal async Task ReviewVariantAsync(Guid id)
    {
        await FlushScriptAsync();
        await inheritanceGate.WaitAsync();
        try
        {
            inheritanceTimer.Stop();
            while (File is { } file)
            {
                var update = await Operations.RunAsync("VariantReview", context => Task.Run(() =>
                    CompositionVariants.CheckAsync(file, id, context.CancellationToken), context.CancellationToken),
                    canCancel: true);
                CheckVariantFile(file);
                if (!update.HasChanges)
                {
                    await Choose(Window, UiLanguage.Get("VariantReview"),
                        UiLanguage.Format("VariantFollow", update.Incoming!.Name), UiLanguage.Get("Ok"));
                    return;
                }
                var window = new VariantUpdateWindow(file, update, transport.Position, trust.IsTrusted);
                var choice = await window.ShowDialog<CompositionUpdate?>(Window);
                await window.Cleanup;
                if (choice is null)
                {
                    return;
                }
                try
                {
                    CheckVariantFile(file);
                    var (next, retained) = await Operations.RunAsync("VariantReview", context => Task.Run(async () =>
                    {
                        var versions = new ProjectVersions(file).ProtectedVersions();
                        var project = await CompositionVariants.ApplyAsync(file, choice, context.CancellationToken);
                        return (project, versions);
                    }, context.CancellationToken), canCancel: true);
                    CheckVariantFile(file);
                    ApplyStructure(TimelineFiles.Capture(file.Document), next, "VariantUpdateAction", retained: retained);
                    return;
                }
                catch (VariantStaleException error)
                {
                    if (await Choose(Window, UiLanguage.Get("VariantReview"), error.Message, UiLanguage.Get("VariantRetry"),
                            UiLanguage.Get("Cancel")) != 1)
                    {
                        return;
                    }
                }
            }
        }
        finally
        {
            inheritanceGate.Release();
            if (File is not null)
            {
                inheritanceTimer.Start();
            }
        }
    }

    private void CheckVariantFile(ProjectFile file)
    {
        if (File != file)
        {
            throw new VariantStaleException();
        }
    }
}
