using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Variants;
using NanoVideo.Desktop.Workbench;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class VariantUpdateTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-variant-review-");

    [AvaloniaFact]
    public async Task CompareFrozenFramesAndApplyOnlyAfterAnExplicitChoice()
    {
        var (file, update) = await VariantReviewProject.CreateAsync(root.FullName);
        var owner = new Window();
        owner.Show();
        var window = new VariantUpdateWindow(file, update, 1.5, false) { Width = 700, Height = 528 };
        try
        {
            var result = window.ShowDialog<CompositionUpdate?>(owner);
            var model = window.Model;
            await model.PreviewReady;
            Assert.False(model.HasMessage, model.Message);
            Assert.False(window.FindControl<Button>("Apply")!.IsEffectivelyEnabled);
            Assert.Equal(45, model.Frame);
            Assert.Equal(239, model.LastFrame);
            Assert.Equal(3, model.Artworks.Length);
            Assert.Equal("ECLIPSE", model.Detail.Base);
            Assert.Equal("NIGHT DRIVE", model.Detail.Local);
            Assert.Equal("AFTERGLOW", model.Detail.Source);
            var before = Sample(model.Before!, 15, 18);
            var after = Sample(model.After!, 15, 18);
            Assert.NotEqual(before, after);
            var content = Encoded(model.After!);
            Click(window, "Next");
            await model.PreviewReady;
            Assert.Equal(46, model.Frame);
            Assert.NotEqual(content, Encoded(model.After!));
            model.Frame = 120;
            model.Frame = 10;
            model.Frame = 45;
            await model.PreviewReady;
            Assert.Equal(content, Encoded(model.After!));
            Click(window, "Accept");
            await model.PreviewReady;
            Assert.True(model.CanApply);
            Assert.True(window.FindControl<Button>("Apply")!.IsEffectivelyEnabled);
            Assert.NotEqual(content, Encoded(model.After!));
            Assert.Equal(before, Sample(model.Before!, 15, 18));
            Click(window, "Revisit");
            await model.PreviewReady;
            Assert.False(model.CanApply);
            Assert.Equal(content, Encoded(model.After!));
            Click(window, "Keep");
            await model.PreviewReady;
            model.Artwork = model.Artworks[1];
            await model.PreviewReady;
            Assert.False(model.HasMessage, model.Message);
            Assert.Equal(45, model.Frame);
            Assert.Equal(before, Sample(model.Before!, 15, 18));
            Assert.Equal(after, Sample(model.After!, 15, 18));
            Click(window, "Apply");
            var selected = Assert.IsType<CompositionUpdate>(await result);
            Assert.True(selected.CanApply);
            Assert.Equal("NIGHT DRIVE", selected.Candidate.Sequence.Tracks[0].Clips[0].Text!.Content);
            Assert.Equal(50, update.Current.Sequence.Tracks[0].Clips[0].Text!.FontSize);
            Assert.Equal(54, selected.Candidate.Sequence.Tracks[0].Clips[0].Text!.FontSize);
        }
        finally
        {
            window.Close();
            owner.Close();
            await window.Cleanup;
        }
        AssertNoSnapshots(file);
    }

    [AvaloniaFact]
    public async Task RebindAndCancelLeaveTheSavedProjectAndPreviewFoldersUntouched()
    {
        var (file, update) = await VariantReviewProject.CreateAsync(root.FullName, replace: true);
        var owner = new Window();
        owner.Show();
        var window = new VariantUpdateWindow(file, update, 0, false);
        try
        {
            var result = window.ShowDialog<CompositionUpdate?>(owner);
            await window.Model.PreviewReady;
            Assert.True(window.Model.Detail.CanRebind);
            Assert.Equal("替换标题", Assert.Single(window.Model.Targets).Name);
            var old = update.Current.Sequence.Tracks[0].Clips[0];
            Click(window, "Rebind");
            Assert.True(window.Model.CanApply);
            var replacement = window.Model.Update.Candidate.Sequence.Tracks[0].Clips[0];
            Assert.Equal(old.Id, replacement.Id);
            Assert.Equal(old.Text!.Content, replacement.Text!.Content);
            Assert.Equal("替换标题", replacement.Name);
            Assert.Equal("主标题", old.Name);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Assert.Null(await result);
        }
        finally
        {
            window.Close();
            owner.Close();
            await window.Cleanup;
        }
        AssertNoSnapshots(file);
    }

    [AvaloniaFact]
    public async Task PlacementUsesSelectedAnchorAndSurvivesReconsideration()
    {
        var (file, update) = await VariantReviewProject.CreateAsync(root.FullName, insert: true);
        var window = new VariantUpdateWindow(file, update, 0, false) { Width = 700, Height = 528 };
        try
        {
            window.Show();
            var model = window.Model;
            await model.PreviewReady;
            Assert.True(model.Detail.CanPlace);
            var anchor = model.Targets[^1];
            model.Target = anchor;
            Click(window, "PlaceAfter");
            var tracks = model.Update.Candidate.Sequence.Tracks;
            Assert.Equal(anchor.Id, tracks[^2].Id);
            Assert.Equal("本地标志", tracks[^1].Name);
            Click(window, "Revisit");
            Assert.False(model.CanApply);
            Click(window, "Accept");
            Assert.True(model.CanApply);
            Assert.Single(model.Update.Candidate.Variant!.Unmatched);
        }
        finally
        {
            window.Close();
            await window.Cleanup;
        }
        AssertNoSnapshots(file);
    }

    [AvaloniaFact]
    public async Task UntrustedPreviewRejectsScriptWithoutHidingTheReviewOrLeavingASnapshot()
    {
        var (file, update) = await VariantReviewProject.CreateAsync(root.FullName, script: true);
        var window = new VariantUpdateWindow(file, update, 0, false);
        try
        {
            window.Show();
            await window.Model.PreviewReady;
            Assert.Equal(UiLanguage.Get("PipelineScriptTrust"), window.Model.Message);
            Assert.Null(window.Model.Before);
            Assert.Null(window.Model.After);
            Assert.True(window.Model.Detail.NeedsChoice);
            Click(window, "Cancel");
            Assert.False(window.IsVisible);
        }
        finally
        {
            window.Close();
            await window.Cleanup;
        }
        AssertNoSnapshots(file);
    }

    [AvaloniaFact]
    public async Task CurrentDesignPreviewKeepsUncommittedActiveSequence()
    {
        var (file, update) = await VariantReviewProject.CreateAsync(root.FullName);
        var current = TimelineFiles.Select(file.Document, update.VariantId);
        var backdrop = current.Sequence.Tracks[^1];
        var clip = backdrop.Clips[0] with { Shape = new() { Fill = 0xFFB35319 } };
        var changed = current with { Sequence = new() { Tracks = [backdrop with { Clips = [clip] }] } };
        using (var preview = await DesignPreview.OpenAsync(file with { Document = changed }, changed.TimelineId, false, default))
        {
            using var bitmap = await preview.DrawAsync(0, default);
            Assert.Equal(new SKColor(0xFFB35319), Sample(bitmap, 10, 15));
        }
        AssertNoSnapshots(file);
    }

    private static SKColor Sample(Bitmap bitmap, int x, int y)
    {
        using var image = SKBitmap.Decode(Encoded(bitmap));
        return image.GetPixel(x, y);
    }

    private static byte[] Encoded(Bitmap bitmap)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream, PngBitmapEncoderOptions.Default);
        return stream.ToArray();
    }

    private static void Click(Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var button = window.FindControl<Button>(name)!;
        Assert.True(button.IsEffectivelyVisible && button.IsEffectivelyEnabled, name);
        var point = button.TranslatePoint(new Rect(button.Bounds.Size).Center, window)!.Value;
        Assert.True(new Rect(window.Bounds.Size).Contains(point), name);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void AssertNoSnapshots(ProjectFile file) =>
        Assert.Empty(Directory.EnumerateDirectories(Path.Combine(file.DirectoryPath, "versions", "queue")));

    public void Dispose() => root.Delete(true);
}
