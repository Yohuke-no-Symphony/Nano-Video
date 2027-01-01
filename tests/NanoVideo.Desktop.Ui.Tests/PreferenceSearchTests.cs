using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class PreferenceSearchTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("nv-preferences-search-");
    private readonly string originalLanguage = UiLanguage.Current;
    private readonly PreferencesWindow dialog;
    private readonly PreferencesViewModel model;

    public PreferenceSearchTests()
    {
        dialog = new(new StudioHost(directory.FullName));
        model = Assert.IsType<PreferencesViewModel>(dialog.DataContext);
    }

    [AvaloniaFact]
    public void SearchPreservesDraftsAndTargetsTheVisibleCacheControlOnlyOnConfirmation()
    {
        dialog.Show();
        Render();
        var draft = !model.ShowFileExtensions;
        dialog.ShowFileExtensions.IsChecked = draft;
        Search("no matching preference");
        Assert.Empty(model.Results);
        Search(UiLanguage.Get("WorkspaceGroup"));
        Assert.Equal(UiLanguage.Get("Workspace"), model.Results[0].Title);
        Search("  gpu  ");
        Assert.True(model.Results.Length >= 2);
        Press(Key.Down);
        Assert.Same(model.Results[1], dialog.SearchResults.SelectedItem);
        Assert.Equal(0, dialog.Pages.SelectedIndex);
        Assert.Equal(draft, model.ShowFileExtensions);

        Search(UiLanguage.Get("Settings.CacheLimit"));
        Press(Key.Enter);
        Assert.Same(dialog.RenderPipelineTab, dialog.Pages.SelectedItem);
        Assert.False(dialog.GpuCacheSize.IsEffectivelyVisible);
        Assert.Contains("preference-match", dialog.GpuCacheModeSelector.Classes);
        dialog.GpuCacheModeSelector.SelectedIndex = 1;
        Render();
        Assert.Empty(model.SearchHint);
        Assert.True(dialog.GpuCacheSize.IsEffectivelyVisible);
        Assert.Contains("preference-match", dialog.GpuCacheSize.Classes);
        Assert.DoesNotContain("preference-match", dialog.GpuCacheModeSelector.Classes);

        dialog.SearchBox.Focus();
        Press(Key.Escape);
        Assert.True(dialog.IsVisible);
        Assert.False(model.Searching);
        Assert.DoesNotContain("preference-match", dialog.GpuCacheSize.Classes);
        Assert.Same(dialog.RenderPipelineTab, dialog.Pages.SelectedItem);
        dialog.Pages.SelectedIndex = 0;
        Render();
        Assert.Equal(draft, dialog.ShowFileExtensions.IsChecked);
    }

    [AvaloniaFact]
    public void ClickingAResultScrollsToTheFieldAndClearingAnEmptyResultRestoresCategories()
    {
        dialog.Height = dialog.MinHeight;
        dialog.Show();
        Render();
        Search("no-matches-937");
        Assert.True(model.NoResults);
        Search("");
        Assert.False(model.NoResults);
        Assert.True(dialog.Categories.IsEffectivelyVisible);
        Search(UiLanguage.Get("Tasks.Limit"));
        Assert.False(dialog.Categories.IsEffectivelyVisible);
        var first = Assert.IsType<ListBoxItem>(dialog.SearchResults.ContainerFromIndex(0));
        var point = first.TranslatePoint(new Rect(first.Bounds.Size).Center, dialog)!.Value;
        dialog.MouseMove(point);
        dialog.MouseDown(point, MouseButton.Left);
        dialog.MouseUp(point, MouseButton.Left);
        Render();
        Assert.Contains("preference-match", dialog.TasksInput.Classes);
        var bottom = dialog.TasksInput.TranslatePoint(new Point(0, dialog.TasksInput.Bounds.Height), dialog)!.Value.Y;
        Assert.True(bottom <= dialog.ApplyButton.TranslatePoint(default, dialog)!.Value.Y);
    }

    [AvaloniaFact]
    public void EditorLocationSearchShowsHowToRevealThePathWithoutSwitchingEditors()
    {
        dialog.Show();
        Render();
        model.Editor = model.Editors.Single(choice => choice.Path == "");
        Search(UiLanguage.Get("EditorLocation"));
        Press(Key.Enter);
        Assert.Same(dialog.ToolsTab, dialog.Pages.SelectedItem);
        Assert.Contains("preference-match", dialog.EditorSelector.Classes);
        Assert.NotEmpty(model.SearchHint);
        Assert.False(model.IsCustom);
        model.Editor = model.Editors.Single(choice => choice.Path is null);
        Render();
        Assert.Contains("preference-match", dialog.EditorInput.Classes);
        Assert.Empty(model.SearchHint);
    }

    [AvaloniaFact]
    public void GlobalSearchFindsFilteredCommandsAndTracksRecordedGestures()
    {
        dialog.Show();
        Render();
        var refresh = model.Visible.Single(item => item.Row?.Command.Id == "Refresh").Row!;
        model.Filter = UiLanguage.Get("Play");
        Assert.DoesNotContain(model.Visible, item => item.Row == refresh);
        Search(refresh.Display);
        Assert.Same(refresh, Assert.Single(model.Results).Command);
        Press(Key.Enter);
        Assert.Same(refresh, model.Selected);
        Assert.Same(model.SelectedItem, dialog.ShortcutList.SelectedItem);
        Assert.True(string.IsNullOrEmpty(model.Filter));

        dialog.RecordButton.RaiseEvent(new(Button.ClickEvent));
        Press(Key.Space);
        Assert.NotEmpty(model.Error);
        Assert.Equal(Key.R, refresh.Gesture!.Key);
        dialog.RecordButton.RaiseEvent(new(Button.ClickEvent));
        Press(Key.F9);
        Assert.Equal(Key.F9, refresh.Gesture!.Key);
        Assert.DoesNotContain(model.Results, result => result.Command == refresh);
        Search("f9");
        Assert.Same(refresh, Assert.Single(model.Results).Command);
        model.Restore();
        Assert.Empty(model.Results);
    }

    [AvaloniaFact]
    public void ActiveSearchRefreshesLocalizedNamesAndGroupPathsWithoutNavigating()
    {
        dialog.Show();
        Search("GPU");
        foreach (var pack in UiLanguage.Packs)
        {
            UiLanguage.Use(pack.LanguageID);
            Render();
            var limit = Assert.Single(model.Results, result => result.Title == UiLanguage.Get("Settings.CacheLimit"));
            Assert.Contains(UiLanguage.Get("Settings.RenderPipeline"), limit.Path);
            Assert.Equal(0, dialog.Pages.SelectedIndex);
        }
    }

    private void Search(string query)
    {
        dialog.SearchBox.Focus();
        dialog.SearchBox.Text = query;
        Render();
    }

    private void Press(Key key)
    {
        dialog.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
        dialog.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);
        Render();
    }

    private void Render()
    {
        Dispatcher.UIThread.RunJobs();
        dialog.UpdateLayout();
        using var frame = dialog.CaptureRenderedFrame();
        Assert.NotNull(frame);
    }

    public void Dispose()
    {
        dialog.Close();
        UiLanguage.Use(originalLanguage);
        directory.Delete(true);
    }
}
