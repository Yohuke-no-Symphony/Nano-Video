using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using NanoVideo.Application.Projects;
using NanoVideo.Desktop.Variants;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed partial class StudioVariantTests
{
    [AvaloniaFact]
    public async Task ConflictsRequireExplicitSelectionOfTheVerifiedWholeOutputAndIgnoreUnrelatedWork()
    {
        var (file, update) = await VariantReviewProject.CreateAsync(root.FullName);
        var versions = new ProjectVersions(file);
        Assert.Null(versions.ValidVersion());
        Assert.NotNull(update.ValidVersion);
        await WithStudio(file, async studio =>
        {
            var missing = studio.ChooseExportVersionAsync(studio.File!);
            var first = Assert.IsType<OutputVersionWindow>(await OwnedWindow(studio, missing));
            var message = Assert.IsType<OutputVersionViewModel>(first.DataContext);
            Assert.False(message.CanExport);
            Assert.True(message.CanResolve);
            Assert.Contains("先行预告", message.Affected);
            Assert.Contains("巡演", message.Affected);
            Assert.False(first.FindControl<Button>("ExportRetained")!.IsVisible);
            first.Close(OutputVersionAction.Export);
            Assert.False((await missing).Proceed);

            var saved = await versions.SaveAsync(ProjectVersions.OutputReference(file.Document.TimelineId));
            var cancel = studio.ChooseExportVersionAsync(studio.File!);
            var second = Assert.IsType<OutputVersionWindow>(await OwnedWindow(studio, cancel));
            second.Close();
            Assert.False((await cancel).Proceed);
            var proceed = studio.ChooseExportVersionAsync(studio.File!);
            var dialog = Assert.IsType<OutputVersionWindow>(await OwnedWindow(studio, proceed));
            var verified = Assert.IsType<OutputVersionViewModel>(dialog.DataContext);
            Assert.Equal(saved.Id, verified.VersionId);
            Assert.True(verified.CanExport);
            Assert.Contains("640 × 360", verified.Format);
            dialog.Close(OutputVersionAction.Export);
            Assert.Equal((true, saved.Id), await proceed);

            var blob = saved.Dependencies.Single(item => item.Id == saved.TimelineId);
            File.AppendAllText(Path.Combine(file.DirectoryPath, "versions", "objects", blob.Hash + ".blob"), "changed");
            var blocked = studio.ChooseExportVersionAsync(studio.File!);
            var invalid = Assert.IsType<OutputVersionWindow>(await OwnedWindow(studio, blocked));
            Assert.False(Assert.IsType<OutputVersionViewModel>(invalid.DataContext).CanExport);
            invalid.Close(OutputVersionAction.Cancel);
            Assert.False((await blocked).Proceed);
            await studio.SwitchTimelineAsync(update.SourceId);
            var independent = await studio.ChooseExportVersionAsync(studio.File!);
            Assert.True(independent.Proceed);
            Assert.Null(independent.Id);
        });
    }

    [AvaloniaFact]
    public async Task ManageOutputRetainsTheSelectedCompositionWithoutSwitchingTheActiveOne()
    {
        var (file, update) = await VariantReviewProject.CreateAsync(root.FullName);
        await WithStudio(file, async studio =>
        {
            var selected = file with { Document = TimelineFiles.Select(file.Document, update.SourceId) };
            var versions = new ProjectVersions(selected);
            Assert.Null(versions.ValidVersion());
            var open = studio.ResourceCommandAsync("OutputVersions", update.SourceId);
            var first = Assert.IsType<OutputVersionWindow>(await OwnedWindow(studio, open));
            Assert.True(Assert.IsType<OutputVersionViewModel>(first.DataContext).CanRetain);
            first.Close(OutputVersionAction.Retain);
            var second = Assert.IsType<OutputVersionWindow>(await OwnedWindow(studio, open));
            var review = Assert.IsType<OutputVersionViewModel>(second.DataContext);
            Assert.True(review.HasVersion);
            Assert.Contains(review.Dependencies, item => item.Icon == "Timeline" && !item.External);
            second.Close();
            await open;
            Assert.Equal(file.Document.TimelineId, studio.Document.TimelineId);
            Assert.Equal(review.VersionId, versions.ValidVersion());
            Assert.Null(new ProjectVersions(studio.File!).ValidVersion());
        });
    }
}
