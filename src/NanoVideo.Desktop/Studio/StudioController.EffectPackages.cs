using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Desktop.Effects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private async Task ExportEffectPackageAsync(Guid? id = null)
    {
        await FlushScriptAsync();
        var entries = Document.Graphs.Where(graph => graph.Kind == GraphKind.Filter && graph.HasTimelineOutput).ToArray();
        if (File is not { } file || entries.Length == 0)
        {
            throw new InvalidOperationException(UiLanguage.Get("EffectPackageNoEntry"));
        }
        if (HasDraft || HasPendingRefresh)
        {
            throw new InvalidOperationException(UiLanguage.Get("ExternalChangesPending"));
        }
        id ??= assets.Model.Selected is { Kind: GraphKind.Filter, ReadOnly: false } selected
            ? selected.Id : CurrentDefinition?.Id;
        var choices = new ComboBox
        {
            ItemsSource = entries.Select(graph => graph.Name).ToArray(),
            SelectedIndex = Math.Max(0, Array.FindIndex(entries, graph => graph.Id == id)),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var images = new CheckBox { Content = UiLanguage.Get("EffectPackageImages"), IsChecked = false };
        var actions = Row();
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        var title = UiLanguage.Get("EffectPackageExportAction");
        var dialog = Dialog(title, Column(choices, Label(UiLanguage.Get("EffectPackageExportHint")), images, actions));
        actions.Children.Add(Button(UiLanguage.Get("Cancel"), () => dialog.Close(false)));
        actions.Children.Add(Button(title, () => dialog.Close(true), true));
        if (!await dialog.ShowDialog<bool>(Window) || choices.SelectedIndex < 0)
        {
            return;
        }
        var entry = entries[choices.SelectedIndex];
        var includeImages = images.IsChecked == true;
        var target = await Window.StorageProvider.SaveFilePickerAsync(new()
        {
            Title = title, SuggestedFileName = entry.Name + EffectPackage.EXTENSION,
            DefaultExtension = EffectPackage.EXTENSION.TrimStart('.'), ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType(title) { Patterns = ["*" + EffectPackage.EXTENSION] }]
        });
        if (target?.TryGetLocalPath() is not { } path)
        {
            return;
        }
        await Operations.RunAsync("Tasks.ExportEffect", context =>
        {
            if (file != File || HasDraft || HasPendingRefresh)
            {
                throw new InvalidOperationException(UiLanguage.Get("CompositionChanged"));
            }
            return Task.Run(() =>
            {
                var token = context.CancellationToken;
                if (TimelineFiles.HasExternalChanges(file))
                {
                    throw new IOException(UiLanguage.Get("ExternalChangesPending"));
                }
                return EffectPackage.Export(file, entry.Id, path, includeImages, overwrite: true, token, context.EnterCommit);
            }, context.CancellationToken);
        }, canCancel: true, resource: path);
    }

    private async Task ImportEffectPackageAsync(string? path = null)
    {
        path ??= (await Pick(Window, UiLanguage.Get("EffectPackageImport"), false, "*" + EffectPackage.EXTENSION))
            .FirstOrDefault();
        if (path is null)
        {
            return;
        }
        await FlushScriptAsync();
        if (File is not { } file || HasDraft || HasPendingRefresh)
        {
            throw new InvalidOperationException(UiLanguage.Get("ExternalChangesPending"));
        }
        var preferred = assets.Model.Selected?.Id;
        var review = await Operations.RunAsync("Tasks.ReviewEffect", context => Task.Run(() =>
        {
            var token = context.CancellationToken;
            return EffectPackage.Open(path, token).Review(file, preferred, token);
        }, context.CancellationToken), canCancel: true, resource: path);
        if (File != file)
        {
            throw new InvalidOperationException(UiLanguage.Get("CompositionChanged"));
        }
        var model = new EffectImportViewModel(review, Modified);
        var choice = await new EffectImportWindow(model).ShowDialog<int>(Window);
        if (choice is 1 or 2)
        {
            await PublishEffectPackageAsync(review, model.Reuse, choice == 2);
        }
    }

    internal async Task PublishEffectPackageAsync(EffectImportReview review, bool reuse, bool update)
    {
        var file = review.Target;
        var project = ProjectId;
        var revision = Revision;
        void Check()
        {
            if (File != file || project != ProjectId || revision != Revision || HasDraft || HasPendingRefresh || closing)
            {
                throw new InvalidOperationException(UiLanguage.Get("CompositionChanged"));
            }
        }
        Check();
        if (review.Package.ContainsCode && !await ConfirmExternalCodeAsync())
        {
            return;
        }
        var entryId = await Operations.RunAsync("Tasks.ImportEffect", async context =>
        {
            Check();
            var token = context.CancellationToken;
            var before = TimelineFiles.Capture(file.Document);
            using var plan = await Task.Run(() => review.Prepare(reuse, update, token), token);
            var after = plan.Result.Document;
            if (review.Package.ContainsCode)
            {
                await Task.Run(() =>
                {
                    var build = ProjectScripts.Compile(after.Scripts, token);
                    if (!build.Success)
                    {
                        var previous = ProjectScripts.Compile(before.Scripts, token).Diagnostics.ToHashSet();
                        if (build.Diagnostics.Any(item => item.IsError && !previous.Contains(item)))
                        {
                            throw new InvalidDataException(build.Message);
                        }
                    }
                }, token);
            }
            Check();
            var id = update ? review.Existing!.Id : after.Graphs.Single(graph =>
                graph.PackageOriginId == review.Package.Manifest.EntryId && before.Graphs.All(old => old.Id != graph.Id)).Id;
            await CommitStructurePlanAsync(file, before, plan, update ? "EffectPackageUpdate" : "EffectPackageImport",
                project, revision, context.EnterCommit, token);
            return id;
        }, canCancel: true);
        if (ProjectId == project)
        {
            assets.SelectResource(entryId);
            if (review.Package.ContainsCode)
            {
                await RequestProjectTrustAsync();
            }
        }
    }
}
