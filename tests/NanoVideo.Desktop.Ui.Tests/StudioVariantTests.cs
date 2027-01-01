using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Variants;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed partial class StudioVariantTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-studio-variant-");

    [AvaloniaFact]
    public async Task ContextMenuCreatesPortraitInSameFolderAndSourceEditsPropagateWithUndo()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Night"));
        await WithStudio(file, async studio =>
        {
            var id = studio.Document.TimelineId;
            var timeline = studio.Document.Timelines.Single();
            var asset = Tree(studio);
            asset.SelectResource(id);
            var menu = asset.CreateContextMenu().Items.OfType<MenuItem>().Select(item => item.Header?.ToString()).ToArray();
            Assert.Contains(UiLanguage.Get("VariantCreate"), menu);
            Assert.DoesNotContain(UiLanguage.Get("VariantReview"), menu);
            var create = studio.ResourceCommandAsync("NewVariant", id);
            var chooser = await OwnedWindow(studio, create);
            chooser.GetVisualDescendants().OfType<CheckBox>().Single(b => b.Name == "VariantPortrait").IsChecked = true;
            chooser.Close(true);
            await create;
            var variant = studio.Document.TimelineId;
            var created = studio.Document.Timelines.Single(t => t.Id == variant);
            Assert.Equal(timeline.Id, created.Variant!.SourceId);
            Assert.Equal(timeline.Width, studio.Document.Height);
            Assert.Equal(timeline.Height, studio.Document.Width);
            Assert.Equal(Path.GetDirectoryName(timeline.Path), Path.GetDirectoryName(created.Path));
            Assert.True(File.Exists(Path.Combine(file.DirectoryPath, created.Path)));
            asset.SelectResource(variant);
            Assert.Contains(asset.CreateContextMenu().Items.OfType<MenuItem>(), item => Equals(item.Header, UiLanguage.Get("VariantReview")));
            await studio.ResourceCommandAsync("OpenVariantSource", variant);
            Assert.Equal(id, studio.Document.TimelineId);
            var fps = new FrameRate(25);
            studio.Edit(studio.Document with { FrameRate = fps });
            await studio.RefreshVariantsAsync();
            TimelineDocument Local() => studio.Document.Timelines.Single(t => t.Id == variant);
            Assert.Equal(fps, Local().FrameRate);
            Assert.Equal(timeline.Width, Local().Height);
            await Execute(studio, "UndoProject");
            Assert.Equal(timeline.FrameRate, Local().FrameRate);
            Assert.Equal(fps, studio.Document.FrameRate);
            await Execute(studio, "Save");
            Assert.Equal(timeline.FrameRate, Local().FrameRate);
            await Execute(studio, "RedoProject");
            Assert.Equal(fps, Local().FrameRate);
            await Execute(studio, "Save");
            var reopened = ProjectStore.Open(file.Path).Document;
            Assert.Equal(fps, reopened.Timelines.Single(t => t.Id == variant).FrameRate);
            await Execute(studio, "Undo");
            Assert.Equal(timeline.FrameRate, studio.Document.FrameRate);
        });
    }

    [AvaloniaFact]
    public async Task OneConsoleIssueLocatesSharedReviewAndReplaysAsOneAction()
    {
        var (file, update) = await VariantReviewProject.CreateAsync(root.FullName);
        await WithStudio(file, async studio =>
        {
            var active = file.Document.TimelineId;
            await studio.RefreshVariantsAsync();
            await studio.RefreshDiagnosticsAsync();
            var issue = Assert.Single(studio.ConsoleModel.Rows, row => row.Origin == "Composition");
            Assert.Equal(update.VariantId, issue.TimelineId);
            var compare = studio.LocateConsoleAsync(issue);
            var dialog = Assert.IsType<VariantUpdateWindow>(await OwnedWindow(studio, compare));
            await dialog.Model.PreviewReady;
            var keep = dialog.FindControl<Button>("Keep")!;
            keep.Command!.Execute(keep.CommandParameter);
            Assert.True(dialog.Model.CanApply);
            dialog.Close(dialog.Model.Update);
            await compare;

            Clip Title() => studio.Document.Timelines.Single(t => t.Id == update.VariantId).Sequence.Tracks[0].Clips[0];
            Assert.Equal(active, studio.Document.TimelineId);
            Assert.Equal("NIGHT DRIVE", Title().Text!.Content);
            Assert.Equal(54, Title().Text!.FontSize);
            await studio.RefreshVariantsAsync();
            await studio.RefreshDiagnosticsAsync();
            Assert.DoesNotContain(studio.ConsoleModel.Rows, item => item.Origin == "Composition");
            await Execute(studio, "UndoProject");
            Assert.Equal(50, Title().Text!.FontSize);
            Assert.Equal(active, studio.Document.TimelineId);
            await Execute(studio, "RedoProject");
            Assert.Equal(54, Title().Text!.FontSize);
        });
    }

    [AvaloniaFact]
    public async Task RecoverRemovedEditOntoTheReplacementAndUndoOnlyTheRecovery()
    {
        var (file, update) = await VariantReviewProject.CreateAsync(root.FullName, replace: true);
        var conflict = Assert.Single(update.Conflicts);
        var resolved = CompositionVariants.Resolve(update, new Dictionary<string, VariantResolution>
        {
            [conflict.Id] = new(VariantChoice.Source)
        });
        var accepted = await CompositionVariants.ApplyAsync(file, resolved);
        await WithStudio(file with { Document = accepted }, async studio =>
        {
            TimelineDocument Current() => studio.Document.Timelines.Single(t => t.Id == update.VariantId);
            var edit = Assert.Single(Current().Variant!.Unmatched);
            var target = Assert.Single(CompositionVariants.RecoveryTargets(Current(), edit));
            var recover = studio.ResourceCommandAsync("RecoverVariant", update.VariantId);
            var dialog = await OwnedWindow(studio, recover);
            var picker = dialog.GetVisualDescendants().OfType<ComboBox>().Single(b => b.Name == "RetainedTargets");
            picker.SelectedIndex = 1;
            dialog.Close(true);
            await recover;
            Assert.Empty(Current().Variant!.Unmatched);
            var title = Current().Sequence.Tracks[0].Clips[0];
            Assert.Equal(target.Key, title.Id);
            Assert.Equal("NIGHT DRIVE", title.Text!.Content);
            await Execute(studio, "UndoProject");
            Assert.Single(Current().Variant!.Unmatched);
            Assert.Equal("ECLIPSE", Current().Sequence.Tracks[0].Clips[0].Text!.Content);
        });
    }

    private async Task WithStudio(ProjectFile file, Func<StudioController, Task> run)
    {
        var window = App.CreateMainWindow();
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = false });
        var studio = new StudioController(window, host);
        try
        {
            studio.Attach(file);
            window.Show();
            await run(studio);
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray())
            {
                dialog.Close();
            }
            studio.Attach(file);
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
            window.Close();
        }
    }

    private static async Task<Window> OwnedWindow(StudioController studio, Task command)
    {
        while (!command.IsCompleted && studio.Window.OwnedWindows.Count == 0)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
        if (command.IsCompleted)
        {
            await command;
        }
        return Assert.Single(studio.Window.OwnedWindows);
    }

    private static AssetTreeView Tree(StudioController studio) => Assert.IsType<AssetTreeView>(
        studio.Window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Assets).Body.Content);

    private static Task Execute(StudioController studio, string id) =>
        Assert.IsAssignableFrom<IAsyncRelayCommand>(studio.Window.Commands.Single(item => item.Id == id).Command)
            .ExecuteAsync(null);

    public void Dispose() => root.Delete(true);
}
