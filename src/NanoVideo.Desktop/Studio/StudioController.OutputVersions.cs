using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Variants;
using NanoVideo.Desktop.Workbench;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    internal async Task ManageOutputAsync(Guid id)
    {
        if (File is null)
        {
            return;
        }
        await FlushScriptAsync();
        while (File is { } file && file.Document.Timelines.Any(t => t.Id == id))
        {
            var target = file with { Document = TimelineFiles.Select(file.Document, id) };
            var review = (await InspectOutputAsync(target, false))!;
            CheckVariantFile(file);
            var action = await new OutputVersionWindow(review).ShowDialog<OutputVersionAction>(Window);
            CheckVariantFile(file);
            if (action == OutputVersionAction.Retain && review.CanRetain)
            {
                if (code.HasUnappliedChanges || CompilationStatus is not null)
                {
                    throw new InvalidOperationException(UiLanguage.Get("ExportFixScripts"));
                }
                if (pendingRefresh)
                {
                    throw new InvalidOperationException(UiLanguage.Get("ExportRefreshAssets"));
                }
                if (review.HasVersion && await Choose(Window, UiLanguage.Get("VersionPin"),
                        UiLanguage.Format("VersionReplace", target.Document.TimelineName), UiLanguage.Get("VersionPin"),
                        UiLanguage.Get("Cancel")) != 1)
                {
                    continue;
                }
                CheckVariantFile(file);
                var copyLinked = review.CopyLinked;
                await Operations.RunAsync("Tasks.RetainOutput", context => Task.Run(async () =>
                {
                    var token = context.CancellationToken;
                    var result = await CompositionVariants.RefreshOutputAsync(target, token);
                    result.ThrowIfFailed();
                    if (result.Conflicts.Length != 0)
                    {
                        throw new VariantStaleException();
                    }
                    var versions = new ProjectVersions(target with { Document = result.Document });
                    await versions.SaveAsync(ProjectVersions.OutputReference(id), copyLinked, token);
                }, context.CancellationToken), canCancel: true);
                continue;
            }
            if (action == OutputVersionAction.Clean)
            {
                if (await Choose(Window, UiLanguage.Get("VersionClean"), UiLanguage.Get("VersionCleanNote"),
                        UiLanguage.Get("Cancel"), UiLanguage.Get("Clear")) == 2)
                {
                    CheckVariantFile(file);
                    var historyItems = StructureHistory();
                    var retained = projectUndo.Concat(projectRedo).SelectMany(entry => entry.RetainedVersions).Distinct().ToArray();
                    var result = await Operations.RunAsync("Tasks.CleanVersions", context => Task.Run(() =>
                    {
                        context.EnterCommit();
                        return new ProjectVersions(target).CollectHistory(historyItems, retained);
                    }));
                    await Choose(Window, UiLanguage.Get("VersionManage"), UiLanguage.Format("VersionCleaned", result.Versions,
                        result.Objects, OutputDependency.FormatSize(result.Bytes)), UiLanguage.Get("Ok"));
                }
                continue;
            }
            await FollowVersionIssueAsync(review, action);
            return;
        }
    }

    private async Task<OutputVersionViewModel?> InspectOutputAsync(ProjectFile file, bool exportingNow)
    {
        var trusted = trust.IsTrusted;
        return await Operations.RunAsync("Tasks.InspectVersion", context => Task.Run(async () =>
        {
            var token = context.CancellationToken;
            var output = await CompositionVariants.RefreshOutputAsync(file, token);
            if (exportingNow && output.Conflicts.Length == 0 && output.Failures.Length == 0)
            {
                return null;
            }
            return await OutputVersionViewModel.InspectAsync(file, output, exportingNow, trusted, token);
        }, context.CancellationToken), canCancel: true, keepHistory: false);
    }

    internal async Task<(bool Proceed, string? Id)> ChooseExportVersionAsync(ProjectFile file)
    {
        if (file.Document.Timelines.All(t => t.Variant is null))
        {
            return (true, null);
        }
        var review = await InspectOutputAsync(file, true);
        CheckVariantFile(file);
        if (review is null)
        {
            return (true, null);
        }
        var action = await new OutputVersionWindow(review).ShowDialog<OutputVersionAction>(Window);
        CheckVariantFile(file);
        if (action == OutputVersionAction.Export && review.CanExport)
        {
            return (true, review.VersionId);
        }
        await FollowVersionIssueAsync(review, action);
        return (false, null);
    }

    private async Task FollowVersionIssueAsync(OutputVersionViewModel review, OutputVersionAction action)
    {
        if (action == OutputVersionAction.Resolve && review.CanResolve && review.TargetId is { } id)
        {
            await ReviewVariantAsync(id);
        }
        else if (action == OutputVersionAction.Repair)
        {
            Window.ShowPanel(WorkbenchPanel.Assets);
            if (review.TargetId is { } assetId)
            {
                assets.SelectResource(assetId);
            }
        }
    }
}
