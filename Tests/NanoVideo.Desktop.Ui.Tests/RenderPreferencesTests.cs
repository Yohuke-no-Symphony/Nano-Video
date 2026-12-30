using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class RenderPreferencesTests
{
    [AvaloniaFact]
    public void PipelineTabKeepsSelectionsAcrossLanguagesAndAppliesChangesTogether()
    {
        var directory = Directory.CreateTempSubdirectory("nv-render-settings-");
        var language = UiLanguage.Current;
        var host = new StudioHost(directory.FullName);
        var dialog = new PreferencesWindow(host);
        try
        {
            dialog.Show();
            dialog.Pages.SelectedItem = dialog.RenderPipelineTab;
            Render(dialog);
            Assert.Equal(0, dialog.PreviewQualitySelector.SelectedIndex);
            Assert.Equal(0, dialog.PreviewFrameRateSelector.SelectedIndex);
            Assert.Equal(0, dialog.GpuCacheModeSelector.SelectedIndex);
            Assert.False(dialog.GpuCacheSize.IsEffectivelyVisible);
            dialog.PreviewDecodeSelector.SelectedIndex = (int)HardwareMode.Cpu;
            dialog.PreviewQualitySelector.SelectedIndex = 1;
            dialog.PreviewFrameRateSelector.SelectedIndex = 4;
            dialog.GpuCacheModeSelector.SelectedIndex = 1;
            var limit = PreviewGpuCache.MaximumMiB;
            dialog.GpuCacheSize.Value = limit;
            foreach (var pack in UiLanguage.Packs)
            {
                UiLanguage.Use(pack.LanguageID);
                Render(dialog);
                Assert.Equal(UiLanguage.Get("Settings.RenderPipeline"), dialog.RenderPipelineTab.Header);
                Assert.Equal(UiLanguage.Get("PreviewHalf"), dialog.PreviewQualitySelector.SelectedItem);
                Assert.Equal(UiLanguage.Get("Settings.MatchTimeline"), dialog.PreviewFrameRateSelector.Items[0]);
                Assert.Equal("30 fps", dialog.PreviewFrameRateSelector.SelectedItem);
                Assert.Equal((int)HardwareMode.Cpu, dialog.PreviewDecodeSelector.SelectedIndex);
                Assert.True(dialog.GpuCacheSize.IsEffectivelyVisible);
                Assert.Equal((decimal)PreviewGpuCache.MaximumMiB, dialog.GpuCacheSize.Maximum);
                Assert.Equal(UiLanguage.Format("Settings.CacheCustomHint", limit), dialog.GpuCacheHint.Text);
                Assert.Equal((decimal)limit, dialog.GpuCacheSize.Value);
            }
            Assert.Equal(0, host.Settings.PreviewGpuCacheMiB);
            Assert.Equal(0, host.Settings.PreviewFrameRate);
            dialog.ApplyButton.RaiseEvent(new(Button.ClickEvent));
            Assert.False(dialog.IsVisible);
            var saved = new StudioHost(directory.FullName).Settings;
            Assert.Equal(limit, saved.PreviewGpuCacheMiB);
            Assert.Equal(30, saved.PreviewFrameRate);
            Assert.Equal("Half", saved.PreviewQuality);
            Assert.Equal(HardwareMode.Cpu, saved.PreviewDecodeMode);
        }
        finally
        {
            dialog.Close();
            UiLanguage.Use(language);
            directory.Delete(true);
        }
    }

    [AvaloniaFact]
    public void ClosingDiscardsTheDraftAndSwitchingBackToAutoClearsTheOverride()
    {
        var directory = Directory.CreateTempSubdirectory("nv-render-auto-");
        var host = new StudioHost(directory.FullName);
        var limit = Math.Min(512, PreviewGpuCache.MaximumMiB);
        host.Configure(host.Settings with { PreviewGpuCacheMiB = limit });
        var cancelled = new PreferencesWindow(host);
        var applied = new PreferencesWindow(host);
        try
        {
            cancelled.Show();
            cancelled.Pages.SelectedItem = cancelled.RenderPipelineTab;
            Render(cancelled);
            Assert.Equal(1, cancelled.GpuCacheModeSelector.SelectedIndex);
            Assert.Equal((decimal)limit, cancelled.GpuCacheSize.Value);
            cancelled.GpuCacheModeSelector.SelectedIndex = 0;
            cancelled.PreviewQualitySelector.SelectedIndex = 3;
            cancelled.Close();
            Assert.Equal(limit, host.Settings.PreviewGpuCacheMiB);
            Assert.Equal("Full", host.Settings.PreviewQuality);

            applied.Show();
            applied.Pages.SelectedItem = applied.RenderPipelineTab;
            Render(applied);
            applied.GpuCacheModeSelector.SelectedIndex = 0;
            Render(applied);
            Assert.False(applied.GpuCacheSize.IsEffectivelyVisible);
            applied.ApplyButton.RaiseEvent(new(Button.ClickEvent));
            Assert.Equal(0, new StudioHost(directory.FullName).Settings.PreviewGpuCacheMiB);
        }
        finally
        {
            cancelled.Close();
            applied.Close();
            directory.Delete(true);
        }
    }

    [Fact]
    public void ApplyingOneFieldPreservesOtherWindowsChangesAndValidatesCustomLimits()
    {
        var original = new UserSettings();
        var other = original with { PreviewGpuCacheMiB = 1, PreviewQuality = "Quarter", PreviewFrameRate = 24 };
        var page = new RenderPreferencesViewModel(original) { DecodeMode = (int)HardwareMode.Gpu };
        Assert.Equal(other with { PreviewDecodeMode = HardwareMode.Gpu }, page.Build(other));
        page.CacheMode = 1;
        foreach (var invalid in new decimal?[] { null, -1, 0, 1.5m, page.MaximumMiB + 1 })
        {
            page.CacheMiB = invalid;
            Assert.Throws<InvalidDataException>(() => page.Build(original));
        }
        page.CacheMiB = page.MaximumMiB;
        Assert.Equal(PreviewGpuCache.MaximumMiB, page.Build(original).PreviewGpuCacheMiB);
    }

    private static void Render(PreferencesWindow window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
    }
}
