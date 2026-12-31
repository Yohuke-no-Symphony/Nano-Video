using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Views;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class WorkbenchPreferencesTests
{
    [Fact]
    public void MacTitleBarAlignsToNativeButtonMidpoint()
    {
        foreach (var lights in new[] { new Rect(13, 8, 53, 14), new Rect(19, 17.25, 70, 16) })
        {
            var (height, insets) = TitleBarChrome.Align(lights);
            Assert.True(insets.Left > lights.Right);
            Assert.True(height >= 38);
            Assert.Equal(lights.Center.Y, (height - insets.Bottom) / 2);
        }
    }

    [Fact]
    public void EditorLaunchKeepsPathsAndPositionsSeparate()
    {
        var folder = Directory.CreateTempSubdirectory("vm-ide-");
        try
        {
            var editor = Path.Combine(folder.FullName, "rider");
            File.WriteAllText(editor, "");
            var project = Path.Combine(folder.FullName, "Project files.csproj");
            var source = Path.Combine(folder.FullName, "Script one.cs");
            var command = ExternalEditorLauncher.Build(editor, project, source, 15, 7);
            Assert.False(command.UseShellExecute);
            Assert.Equal([project, "--line", "15", "--column", "7", source], command.ArgumentList);
            var associated = ExternalEditorLauncher.Build("", project, null, 1, 1);
            Assert.True(associated.UseShellExecute);
            Assert.Equal(project, associated.FileName);
            Assert.Throws<FileNotFoundException>(() => ExternalEditorLauncher.Build("absent", project, source, 0, 0));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [AvaloniaFact]
    public void SpacePlaysOnlyOnceAndNeverInterceptsInputOrCanvasPanning()
    {
        var count = 0;
        var button = new Button { Content = "Focus" };
        var text = new TextBox();
        var code = new AvaloniaEdit.TextEditor();
        var graph = new GraphEditorView();
        var window = App.CreateMainWindow();
        try
        {
            window.SetPanel(WorkbenchPanel.Assets, new StackPanel { Children = { button, text, code } });
            window.SetPanel(WorkbenchPanel.Graph, graph);
            window.AddMenuCommand("Playback", "Play", new RelayCommand(() => count++));
            window.Show();
            Render(window);
            button.Focus();
            window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
            Press(window, Key.Space);
            Assert.Equal(1, count);
            text.Focus();
            Press(window, Key.Space);
            code.TextArea.Focus();
            Press(window, Key.Space);
            Assert.Equal(1, count);

            window.ShowPanel(WorkbenchPanel.Graph);
            Render(window);
            Assert.True(graph.Canvas.Focus());
            window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
            Assert.Equal(1, count);
            window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
            Assert.Equal(2, count);
            var center = graph.Canvas.TranslatePoint(new Rect(graph.Canvas.Bounds.Size).Center, window)!.Value;
            window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
            window.MouseDown(center, MouseButton.Left);
            window.MouseMove(center + new Vector(30, 20));
            window.MouseUp(center + new Vector(30, 20), MouseButton.Left);
            window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
            Assert.Equal(2, count);
            Press(window, Key.Space);
            Assert.Equal(3, count);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void FloatingWindowFollowsRebindingsAndCannotLeakIntoOtherProjects()
    {
        var count = 0;
        var other = 0;
        var window = App.CreateMainWindow();
        var second = App.CreateMainWindow();
        var button = new Button();
        try
        {
            window.SetPanel(WorkbenchPanel.Properties, button);
            window.AddMenuCommand("File", "Refresh", new RelayCommand(() => count++));
            second.AddMenuCommand("File", "Refresh", new RelayCommand(() => other++));
            second.Show();
            window.Show();
            Render(window);
            window.Workbench.Float(WorkbenchPanel.Properties);
            Render(window);
            var host = Assert.IsAssignableFrom<Window>(TopLevel.GetTopLevel(button));
            Assert.NotSame(window, host);
            button.Focus();
            var modifier = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
            Press(host, Key.F5);
            Press(host, Key.R);
            Assert.Equal(0, count);
            Press(host, Key.R, modifier);
            Assert.Equal(1, count);
            window.SetShortcuts(new Dictionary<string, string> { ["Refresh"] = "F8" });
            Press(host, Key.R, modifier);
            Assert.Equal(1, count);
            Press(host, Key.F8);
            Assert.Equal(2, count);
            Assert.Equal(0, other);
            window.SetShortcuts(new Dictionary<string, string> { ["Refresh"] = "" });
            Press(host, Key.F8);
            Assert.Equal(2, count);
        }
        finally
        {
            window.Close();
            second.Close();
        }
    }

    [AvaloniaFact]
    public void SettingsRecordConflictPersistAndChangeLanguageAcrossOpenWindows()
    {
        var directory = Directory.CreateTempSubdirectory("vm-prefs-");
        var host = new StudioHost(directory.FullName);
        var window = App.CreateMainWindow();
        var originalLanguage = UiLanguage.Current;
        var culture = CultureInfo.CurrentCulture;
        var caption = WorkbenchIcon.Button("Fit", "FitAll", () => { });
        var count = 0;
        window.SetPanel(WorkbenchPanel.Assets, caption);
        window.AddMenuCommand("File", "Refresh", new RelayCommand(() => count++));
        window.AddMenuCommand("Playback", "Play", new RelayCommand(() => count++));
        var dialog = new PreferencesWindow(host, window.Commands);
        try
        {
            window.Show();
            dialog.Show(window);
            Render(dialog, "preferences-zh");
            var model = Assert.IsType<PreferencesViewModel>(dialog.DataContext);
            var categories = dialog.Pages.Items.Cast<TabItem>().ToArray();
            var general = categories[0].TranslatePoint(default, dialog)!.Value;
            var tools = categories[1].TranslatePoint(default, dialog)!.Value;
            Assert.Equal(general.X, tools.X);
            Assert.True(tools.Y >= general.Y + categories[0].Bounds.Height);
            var workspace = dialog.GetVisualDescendants().OfType<TextBox>().Single(box => box.Text == model.Workspace);
            Assert.True(workspace.TranslatePoint(default, dialog)!.Value.X > general.X + categories[0].Bounds.Width);
            Assert.Empty(dialog.GetVisualDescendants().OfType<HardwareSelector>());
            dialog.Pages.SelectedItem = dialog.RenderPipelineTab;
            Render(dialog);
            var preview = Assert.Single(dialog.GetVisualDescendants().OfType<HardwareSelector>());
            Assert.NotNull(preview.Template);
            Assert.True(preview.Bounds.Height > 0);
            preview.SelectedIndex = (int)NanoVideo.Core.Projects.HardwareMode.Cpu;
            model.Refresh = 1;
            model.ScriptMode = 1;
            model.Language = Array.IndexOf(model.LanguageIds, "ja-JP");
            UiLanguage.Use("en-US");
            Assert.Equal("File", Assert.IsType<MenuItem>(window.MenuBar.Items[0]).Header);
            Assert.Equal("Fit all nodes", ToolTip.GetTip(caption));
            dialog.Pages.SelectedIndex = 2;
            Render(dialog, "shortcuts-en");
            dialog.RecordButton.RaiseEvent(new(Avalonia.Controls.Button.ClickEvent));
            Assert.True(model.Recording);
            Press(dialog, Key.Space);
            Assert.NotEmpty(model.Error);
            Assert.Equal(0, count);
            var refresh = new KeyGesture(Key.R, OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control);
            Assert.Equal(refresh, model.Selected!.Gesture);
            model.Record(null);
            Assert.Null(model.Selected.Gesture);
            model.Restore();
            Assert.Equal(refresh, model.Selected.Gesture);
            dialog.RecordButton.RaiseEvent(new(Avalonia.Controls.Button.ClickEvent));
            Press(dialog, Key.F9);
            Assert.Equal(Key.F9, model.Selected.Gesture!.Key);
            dialog.RecordButton.RaiseEvent(new(Avalonia.Controls.Button.ClickEvent));
            Assert.True(model.Recording);
            dialog.Pages.SelectedIndex = 1;
            Assert.False(model.Recording);
            UiLanguage.Use("ja-JP");
            Render(dialog, "editors-ja");
            Assert.False(dialog.EditorLocation.IsEffectivelyVisible);
            model.Editor = model.Editors.Single(choice => choice.Path is null);
            Render(dialog);
            Assert.True(dialog.EditorLocation.IsEffectivelyVisible);
            model.Editor = model.Editors.Single(choice => choice.Path == "");
            Assert.Equal("ファイル", Assert.IsType<MenuItem>(window.MenuBar.Items[0]).Header);
            Assert.Equal("全ノードを表示", ToolTip.GetTip(caption));
            Assert.Equal(culture, CultureInfo.CurrentCulture);
            dialog.ApplyButton.RaiseEvent(new(Avalonia.Controls.Button.ClickEvent));
            var saved = new StudioHost(directory.FullName).Settings;
            Assert.Equal("ja-JP", saved.Language);
            Assert.True(saved.OpenScriptsExternally);
            Assert.False(saved.AutoRefreshAssets);
            Assert.Equal(NanoVideo.Core.Projects.HardwareMode.Cpu, saved.PreviewDecodeMode);
            Assert.Equal("F9", saved.Shortcuts["Refresh"]);
        }
        finally
        {
            dialog.Close();
            window.Close();
            UiLanguage.Use(originalLanguage);
            directory.Delete(true);
        }
    }

    [AvaloniaFact]
    public void ShortcutGroupsKeepTheFilteredCommandAndKeycapsInSync()
    {
        var directory = Directory.CreateTempSubdirectory("nv-shortcuts-");
        var originalLanguage = UiLanguage.Current;
        var host = new StudioHost(directory.FullName);
        var window = App.CreateMainWindow();
        _ = new StudioController(window, host);
        var dialog = new PreferencesWindow(host, window.Commands);
        try
        {
            window.Show();
            dialog.Show(window);
            UiLanguage.Use("zh-CN");
            dialog.Height = 800;
            dialog.Pages.SelectedIndex = 2;
            Render(dialog);
            var model = Assert.IsType<PreferencesViewModel>(dialog.DataContext);
            var sections = window.Commands.Select(command => command.Group).Distinct().Select(UiLanguage.Get);
            Assert.Equal(sections, model.Visible.Where(item => !item.IsCommand).Select(item => item.Section));
            var refresh = model.Visible.Single(item => item.Row?.Command.Id == "Refresh");
            dialog.ShortcutList.SelectedItem = refresh;
            dialog.ShortcutList.ScrollIntoView(refresh);
            Render(dialog, "shortcuts-zh");
            var row = Assert.IsType<ShortcutRow>(model.Selected);
            Assert.Equal("Refresh", row.Command.Id);
            Assert.Same(row, dialog.GesturePreview.DataContext);
            var caps = new[] { OperatingSystem.IsMacOS() ? "⌘cmd" : "Ctrl", "R" };
            Assert.Equal(caps, Preview());
            var displayed = dialog.ShortcutList.GetVisualDescendants().OfType<ShortcutKeycaps>()
                .Single(control => control.DataContext == row);
            Assert.Equal(caps, displayed.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text));

            model.Filter = row.Display;
            Render(dialog);
            Assert.Same(row, model.Selected);
            Assert.Equal(2, model.Visible.Length);
            Assert.Equal(UiLanguage.Get("Assets"), model.Visible[0].Section);
            model.Filter = "";
            UiLanguage.Use("en-US");
            dialog.Width = dialog.MinWidth;
            dialog.Height = dialog.MinHeight;
            Render(dialog);
            Assert.Same(row, model.Selected);
            Assert.Equal("Refresh assets", row.Title);
            dialog.RecordButton.RaiseEvent(new(Button.ClickEvent));
            Press(dialog, Key.Escape);
            Assert.False(model.Recording);
            Assert.Equal(caps, Preview());
            model.Record(new(Key.OemPlus, KeyModifiers.Shift));
            Render(dialog);
            Assert.Equal([OperatingSystem.IsMacOS() ? "⇧shift" : "⇧Shift", "+"], Preview());
            model.Record(null);
            Render(dialog);
            Assert.Empty(Preview());
            model.Restore();
            Render(dialog);
            Assert.Equal(caps, Preview());
            model.Filter = "no match for this command";
            Render(dialog);
            Assert.Empty(model.Visible);
            Assert.False(dialog.RecordButton.IsEnabled);
            Assert.Empty(Preview());

            string[] Preview() => dialog.GesturePreview.GetVisualDescendants().OfType<TextBlock>()
                .Select(text => Assert.IsType<string>(text.Text)).ToArray();
        }
        finally
        {
            dialog.Close();
            window.Close();
            UiLanguage.Use(originalLanguage);
            directory.Delete(true);
        }
    }

    [AvaloniaFact]
    public void ChangingLanguagePublishesACompleteResourceSetWithoutInvalidatingEachString()
    {
        var app = Avalonia.Application.Current!;
        var host = (IResourceHost)app;
        var original = UiLanguage.Current;
        var changes = 0;
        void Changed(object? sender, ResourcesChangedEventArgs e) => changes++;
        host.ResourcesChanged += Changed;
        try
        {
            var next = original == "en-US" ? "zh-CN" : "en-US";
            UiLanguage.Use(next);
            Assert.True(app.TryGetResource("NV.Play", null, out var play));
            Assert.Equal(UiLanguage.Get("Play"), play);
            Assert.True(app.TryGetResource("NV.CurrentLanguage", null, out var language));
            Assert.Equal(next, language);
            Assert.InRange(changes, 1, 2);
        }
        finally
        {
            host.ResourcesChanged -= Changed;
            UiLanguage.Use(original);
        }
    }

    [Fact]
    public void LanguageFilesCoverTheSameKeys()
    {
        var keys = UiLanguage.Packs[0].Strings.Keys.Order().ToArray();
        Assert.Equal(3, UiLanguage.Packs.Count);
        foreach (var pack in UiLanguage.Packs)
        {
            Assert.Equal(keys, pack.Strings.Keys.Order().ToArray());
            Assert.All(pack.Strings.Values, text => Assert.False(string.IsNullOrWhiteSpace(text)));
        }
        Assert.Equal("zh-CN", UiLanguage.Resolve("system", CultureInfo.GetCultureInfo("zh-TW")));
        Assert.Equal("ja-JP", UiLanguage.Resolve("system", CultureInfo.GetCultureInfo("ja")));
        Assert.Equal("en-US", UiLanguage.Resolve("system", CultureInfo.GetCultureInfo("de-DE")));
    }

    [AvaloniaFact]
    public void InspectorSwitchesLanguageAndDialogContentKeepsUserNames()
    {
        var original = UiLanguage.Current;
        var directory = Directory.CreateTempSubdirectory("nv-inspector-");
        var window = App.CreateMainWindow();
        try
        {
            var controller = new StudioController(window, new StudioHost(directory.FullName));
            window.Show();
            var properties = window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Properties).Body;
            foreach (var language in new[] { "en-US", "ja-JP", "zh-CN" })
            {
                UiLanguage.Use(language);
                Render(window);
                var labels = properties.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text).ToArray();
                Assert.Contains(UiLanguage.Get("InspectorVisualAssets"), labels);
                Assert.Contains(UiLanguage.Get("InspectorAudioMidi"), labels);
                Assert.Equal("保存", StudioUi.Label("保存").Text);
                Assert.Equal("取消", StudioUi.Button("取消", () => { }).Content);
                Assert.Equal("Save", StudioUi.Label("Save").Text);
                var play = Assert.Single(controller.Window.Commands, command => command.Id == "Play");
                Assert.Equal("Playback", play.Group);
                Assert.Equal(UiLanguage.Get("Play"), play.Label);
            }
        }
        finally
        {
            window.Close();
            UiLanguage.Use(original);
            directory.Delete(true);
        }
    }

    [AvaloniaFact]
    public void TimelineRangeChangesLanguageWithoutTranslatingTheUserName()
    {
        var original = UiLanguage.Current;
        var file = TimelineFiles.Prepare(new("test.nvproj", ProjectDocument.CreateDefault("保存")));
        var tabs = new TimelineSummary();
        var window = new Window { Width = 760, Height = 100, Content = tabs };
        try
        {
            window.Show();
            tabs.ShowProject(file.Document);
            UiLanguage.Use("en-US");
            Render(window);
            var labels = tabs.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text).ToArray();
            Assert.Contains("保存", labels);
            Assert.Contains("Full timeline", labels);
            tabs.ShowProject(file.Document with { Range = new(4, null, true) });
            UiLanguage.Use("ja-JP");
            Render(window);
            var updated = tabs.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text).ToArray();
            Assert.Contains("保存", updated);
            Assert.Contains(updated, text => text?.StartsWith("短編") == true && text.EndsWith("末尾"));
        }
        finally
        {
            window.Close();
            UiLanguage.Use(original);
        }
    }

    private static void Press(Window window, Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPress(key, modifiers, PhysicalKey.None, null);
        window.KeyRelease(key, modifiers, PhysicalKey.None, null);
    }

    private static void Render(Window window, string? file = null)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (file is not null && Environment.GetEnvironmentVariable("NANOVIDEO_PREFERENCES_CAPTURE") is { } output)
        {
            Directory.CreateDirectory(output);
            frame.Save(Path.Combine(output, file + ".png"), PngBitmapEncoderOptions.Default);
        }
    }
}
