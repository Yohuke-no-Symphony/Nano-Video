using Avalonia.Platform.Storage;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private async Task ExportAssetPackageAsync(Guid[]? ids = null)
    {
        await FlushScriptAsync();
        if (File is not { } file || HasDraft || HasPendingRefresh)
        {
            throw new InvalidOperationException(UiLanguage.Get("ExternalChangesPending"));
        }
        var roots = ids ?? assets.PackageSelection();
        var files = await Operations.RunAsync("Tasks.ReviewAssetPackage", context => Task.Run(() =>
            AssetPackage.Browse(file, context.CancellationToken), context.CancellationToken), canCancel: true);
        var model = new AssetPackageViewModel(files, roots);
        if (!await new AssetPackageWindow(model).ShowDialog<bool>(Window) || !model.Ready)
        {
            return;
        }
        var selection = model.Selection;
        var title = model.Title;
        var target = await Window.StorageProvider.SaveFilePickerAsync(new()
        {
            Title = title, SuggestedFileName = Path.GetFileNameWithoutExtension(file.Path) + AssetPackage.EXTENSION,
            DefaultExtension = AssetPackage.EXTENSION.TrimStart('.'), ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType(title) { Patterns = ["*" + AssetPackage.EXTENSION] }]
        });
        if (target?.TryGetLocalPath() is not { } path)
        {
            return;
        }
        await Operations.RunAsync("Tasks.ExportAssetPackage", context =>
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
                return AssetPackage.Export(file, selection, path, includeDependencies: false, overwrite: true, token,
                    context.EnterCommit, expandMembers: false);
            }, context.CancellationToken);
        }, canCancel: true, resource: path);
    }

    private async Task ImportAssetPackageAsync(string? path = null)
    {
        path ??= (await Pick(Window, UiLanguage.Get("AssetPackageImport"), false, "*" + AssetPackage.EXTENSION))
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
        var review = await Operations.RunAsync("Tasks.ReviewAssetPackage", context => Task.Run(() =>
        {
            var token = context.CancellationToken;
            return AssetPackage.Open(path, token).Review(file, token);
        }, context.CancellationToken), canCancel: true, resource: path);
        if (File != file)
        {
            throw new InvalidOperationException(UiLanguage.Get("CompositionChanged"));
        }
        var model = new AssetPackageViewModel(review, Modified);
        if (await new AssetPackageWindow(model).ShowDialog<bool>(Window) && model.Ready)
        {
            await PublishAssetPackageAsync(model.Review!, model.Choices);
        }
    }

    internal async Task PublishAssetPackageAsync(AssetImportReview review, IReadOnlyDictionary<Guid, AssetImportAction> choices)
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
        var entryId = await Operations.RunAsync("Tasks.ImportAssetPackage", async context =>
        {
            Check();
            var token = context.CancellationToken;
            var before = TimelineFiles.Capture(file.Document);
            using var plan = await Task.Run(() => review.Prepare(choices, token), token);
            var after = plan.Result.Document;
            if (review.Package.ContainsCode)
            {
                await Task.Run(() =>
                {
                    var build = ProjectScripts.CompileProject(after.Scripts, after.Resources,
                        plan.ReadProposedBinary, false, token, file.CacheProjectDirectory);
                    if (!build.Success)
                    {
                        var previous = ProjectScripts.CompileProject(before.Scripts, before.Resources,
                            r => System.IO.File.ReadAllBytes(AssetDisk.Resolve(file.DirectoryPath, r.Path)), false, token,
                            file.CacheProjectDirectory)
                            .Diagnostics.ToHashSet();
                        if (build.Diagnostics.Any(item => item.IsError && !previous.Contains(item)))
                        {
                            throw new InvalidDataException(build.Message);
                        }
                    }
                }, token);
            }
            Check();
            var id = plan.ImportedAssets.Values.First();
            await CommitStructurePlanAsync(file, before, plan, "AssetPackageImport",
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
