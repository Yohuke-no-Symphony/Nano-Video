using NanoVideo.Desktop.Workbench;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Startup;
using NanoVideo.Desktop.Assets;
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

    private Task SettingsAsync() => new PreferencesWindow(host, Window.Commands, studio: this).ShowDialog(Window);

    private bool HasPluginType(AssetTreeRow row) =>
        row.PluginType is { } type && row.ParentId is { } id &&
        ProjectEditorAssemblies.Any(assembly => extensions.Origins.TryGetValue(assembly.GetName().Name!, out var origin) &&
            origin == id && assembly.GetType(type.FullName) is not null);

    private bool CanOpenPluginType(AssetTreeRow row) => HasPluginType(row) &&
        (row.PluginType!.IsSettings || extensions.Active.Any(registry =>
            registry.Id == row.PluginType.FullName && registry.Windows.Count == 1));

    private async Task OpenPluginTypeAsync(AssetTreeRow row)
    {
        var project = ProjectId;
        await ProjectEditorLoading;
        if (project != ProjectId || Closing || !CanOpenPluginType(row))
        {
            return;
        }
        var type = row.PluginType!;
        if (type.IsSettings)
        {
            await OpenPluginSettingsAsync(type.FullName);
        }
        else
        {
            var registry = extensions.Active.Single(entry => entry.Id == type.FullName);
            OpenNative(registry, registry.Windows.Keys.Single(), null, false);
        }
    }

    internal async Task OpenPluginSettingsAsync(string typeName)
    {
        var project = ProjectId;
        await ProjectEditorLoading;
        if (project != ProjectId || Closing || !ProjectEditorAssemblies.Any(a => a.GetType(typeName) is not null))
        {
            return;
        }
        var preference = ProjectEditorAssemblies.Any(assembly =>
            assembly.GetType(typeName)?.IsDefined(typeof(Scripting.PreferencesAttribute), false) == true);
        if (preference)
        {
            await new PreferencesWindow(host, Window.Commands, studio: this, typeName: typeName).ShowDialog(Window);
        }
        else
        {
            await ShowProjectSettingsAsync(typeName);
        }
    }

    internal void InspectSettingsResource(Guid id)
    {
        if (SelectAssets([id]))
        {
            TryPingAsset(id);
        }
    }

    private Task ProjectSettingsAsync() => ShowProjectSettingsAsync(null);

    private async Task ShowProjectSettingsAsync(string? typeName)
    {
        var dialog = new ProjectSettingsWindow(() => Document, this, typeName);
        if (await dialog.ShowDialog<ProjectDocument?>(Window) is { } updated)
        {
            Edit(updated);
        }
    }
}
