using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class RenderPreferencesTests
{
    [AvaloniaFact]
    public async Task PipelineHelpOpensOnHoverOrKeyboardAndDoesNotDismissPreferences()
    {
        var directory = Directory.CreateTempSubdirectory("nv-render-help-");
        var dialog = new PreferencesWindow(new StudioHost(directory.FullName));
        try
        {
            dialog.Width = dialog.MinWidth;
            dialog.Show();
            dialog.Pages.SelectedItem = dialog.RenderPipelineTab;
            Render(dialog);
            var buttons = dialog.GetVisualDescendants().OfType<Button>()
                .Where(b => b.Classes.Contains("settings-info")).ToArray();
            Assert.Equal(2, buttons.Length);
            var preview = buttons[0];
            var cache = buttons[1];
            Assert.Equal(UiLanguage.Get("Settings.PreviewScope"), AutomationProperties.GetHelpText(preview));
            Assert.Equal(UiLanguage.Get("Settings.CacheAutomaticHint"), AutomationProperties.GetHelpText(cache));
            Assert.False(ToolTip.GetIsOpen(preview));
            var center = preview.TranslatePoint(new Rect(preview.Bounds.Size).Center, dialog)!.Value;
            dialog.MouseMove(center);
            await Task.Delay(ToolTip.GetShowDelay(preview) + 100, TestContext.Current.CancellationToken);
            Assert.True(ToolTip.GetIsOpen(preview));
            Assert.Equal(UiLanguage.Get("Settings.PreviewScope"), Assert.IsType<TextBlock>(ToolTip.GetTip(preview)).Text);
            dialog.MouseMove(new Point(5, 5));
            Assert.False(ToolTip.GetIsOpen(preview));
            dialog.GpuCacheModeSelector.SelectedIndex = 1;
            Render(dialog);
            cache.Focus(NavigationMethod.Tab);
            dialog.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            dialog.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Assert.True(ToolTip.GetIsOpen(cache));
            Assert.Equal(UiLanguage.Get("Settings.CacheCustomHint"), AutomationProperties.GetHelpText(cache));
            Assert.Equal(UiLanguage.Get("Settings.CacheCustomHint"), Assert.IsType<TextBlock>(ToolTip.GetTip(cache)).Text);
            dialog.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            dialog.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Assert.False(ToolTip.GetIsOpen(cache));
            Assert.True(dialog.IsVisible);
        }
        finally
        {
            dialog.Close();
            directory.Delete(true);
        }
    }

    [AvaloniaFact]
    public void PipelineTabKeepsSelectionsAcrossLanguagesAndAppliesChangesTogether()
    {
        var directory = Directory.CreateTempSubdirectory("nv-render-settings-");
        var language = UiLanguage.Current;
        var host = new StudioHost(directory.FullName);
        var dialog = new PreferencesWindow(host);
        try
        {
            dialog.Width = dialog.MinWidth;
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
                Assert.Equal(UiLanguage.Format("Settings.CacheMaximum", limit), dialog.GpuCacheHint.Text);
                Assert.True(dialog.GpuCacheHint.Bounds is { Width: > 0, Height: > 0 });
                Assert.True(dialog.GpuCacheHint.Bounds.Height <= dialog.GpuCacheSize.Bounds.Height);
                Assert.Equal(UiLanguage.Get("Settings.CacheCustomHint"), dialog.CacheSection.Hint);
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
            Assert.Equal(UiLanguage.Get("Settings.CacheAutomaticHint"), applied.CacheSection.Hint);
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
