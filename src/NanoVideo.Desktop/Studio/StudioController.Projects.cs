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
        var home = new WelcomeWindow { DataContext = new WelcomeViewModel(host, this) };
        host.WindowState.Track(home, welcome: true);
        await home.ShowDialog(Window);
    }

    private async Task OpenPickerAsync(bool newWindow)
    {
        if ((await Pick(Window, UiLanguage.Get("OpenProject"), false, "*.nvproj", "*.nvtimeline")).FirstOrDefault() is { } path)
        {
            await OpenProjectAsync(path, newWindow);
        }
    }

    internal async Task OpenProjectAsync(string path, bool newWindow)
    {
        var result = await host.OpenAsync(this, path, newWindow);
        if (!result.Success && result.Error is not null && Window.IsVisible)
        {
            await Choose(Window, UiLanguage.Get("ActionFailed"), result.Error, UiLanguage.Get("Ok"));
        }
    }

    private async Task CreateAsync(bool copy, LibraryEntry? preset = null)
    {
        if (copy)
        {
            await FlushScriptAsync();
        }
        var dialog = new NewProjectDialog(new NewProjectViewModel(host, Document, File, copy, preset, operations: Operations));
        if (await dialog.ShowDialog<ProjectFile?>(Window) is { } file)
        {
            if (!copy)
            {
                await OpenProjectAsync(file.Path, false);
                return;
            }
            await AttachCopyAsync(file, true);
        }
    }

    internal async Task<ProjectOpenResult> AttachCopyAsync(ProjectFile file, bool interactive)
    {
        if (File is not null)
        {
            SequenceEditor.SaveAudioViewsAs(host.DirectoryPath, file.Path);
        }
        var version = ScriptProjects.ScriptVersion.RequiresCompilation(file.Document)
            ? await Operations.RunAsync("Tasks.CompileScripts", context => Task.Run(() =>
                ScriptProjects.ScriptVersion.Compile(file.Document.Scripts, context.CancellationToken, file.Document.Resources,
                    file.Document.Graphs, file.DirectoryPath), context.CancellationToken), canCancel: true)
            : null;
        Attach(file, version);
        return await host.CompleteOpenAsync(this, interactive);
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
