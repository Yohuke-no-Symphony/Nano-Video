using NanoVideo.Desktop.Workbench;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Startup;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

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
        if ((await Pick(Window, UiLanguage.Get("OpenProject"), false, "*.nvproj", "*.nvtimeline")).FirstOrDefault() is { } path)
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
        var dialog = new NewProjectDialog(new NewProjectViewModel(host, Document, File, copy, preset, operations: Operations));
        if (await dialog.ShowDialog<ProjectFile?>(Window) is { } file)
        {
            if (copy)
            {
                SequenceEditor.SaveAudioViewsAs(host.DirectoryPath, file.Path);
            }
            Attach(file);
            host.Configure(host.Settings.Opened(file));
            await RequestProjectTrustAsync();
        }
    }

    private Task SettingsAsync() => new PreferencesWindow(host, Window.Commands).ShowDialog(Window);

    private async Task ProjectSettingsAsync()
    {
        var dialog = new ProjectSettingsWindow(() => Document);
        if (await dialog.ShowDialog<ProjectDocument?>(Window) is { } updated)
        {
            Edit(updated);
        }
    }
}
