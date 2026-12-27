using Avalonia.Controls;
using VisualMusic.Application.Library;
using VisualMusic.Application.Projects;
using VisualMusic.Desktop.Startup;
using static VisualMusic.Desktop.Studio.StudioUi;

namespace VisualMusic.Desktop.Studio;

internal sealed partial class StudioController
{
    public async Task WelcomeAsync()
    {
        var home = new WelcomeWindow { DataContext = new WelcomeViewModel(host) };
        switch (await home.ShowDialog<string?>(Window))
        {
            case "new":
                await CreateAsync(false);
                break;
            case "open":
                await OpenPickerAsync(false);
                break;
            case "settings":
                await SettingsAsync();
                break;
            case { } path:
                await host.OpenAsync(this, path, false);
                break;
        }
    }

    private async Task OpenPickerAsync(bool newWindow)
    {
        if ((await Pick(Window, "打开工程", false, "*.vmusic")).FirstOrDefault() is { } path)
        {
            await host.OpenAsync(this, path, newWindow);
        }
    }

    private async Task CreateAsync(bool copy, LibraryEntry? preset = null)
    {
        if (!copy && !await CanReplaceAsync())
        {
            return;
        }
        var dialog = new NewProjectDialog(new NewProjectViewModel(host, Document, File, copy, preset));
        if (await dialog.ShowDialog<ProjectFile?>(Window) is { } file)
        {
            Attach(file);
            host.Configure(host.Settings.Opened(file));
        }
    }

    private async Task SettingsAsync()
    {
        var settings = host.Settings;
        var workspace = new TextBox { Text = settings.Workspace, Width = 358 };
        var audio = new CheckBox { Content = "导入音频时默认链接原件", IsChecked = settings.LinkAudio };
        var other = new CheckBox { Content = "导入 MIDI 与曲绘时默认链接原件", IsChecked = settings.LinkOther };
        var save = new NumericUpDown { Minimum = 1, Value = settings.AutoSaveMinutes };
        var backup = new NumericUpDown { Minimum = 1, Value = settings.BackupMinutes };
        var count = new NumericUpDown { Minimum = 1, Value = settings.BackupCount };
        var folder = Row(workspace);
        var buttons = Row();
        var dialog = Dialog("偏好设置", Column(Label("默认工作区"), folder, audio, other,
            Row(Label("自动保存间隔（分钟）"), save), Row(Label("备份间隔（分钟）"), backup),
            Row(Label("保留备份数量"), count), buttons));
        folder.Children.Add(Button("浏览…", async () => workspace.Text = await PickFolder(dialog) ?? workspace.Text));
        buttons.Children.Add(Button("应用", () => dialog.Close(true), true));
        if (await dialog.ShowDialog<bool>(Window))
        {
            host.Configure(settings with
            {
                Workspace = Path.GetFullPath(workspace.Text!), LinkAudio = audio.IsChecked == true,
                LinkOther = other.IsChecked == true, AutoSaveMinutes = (int)save.Value!.Value,
                BackupMinutes = (int)backup.Value!.Value, BackupCount = (int)count.Value!.Value
            });
        }
    }
}
