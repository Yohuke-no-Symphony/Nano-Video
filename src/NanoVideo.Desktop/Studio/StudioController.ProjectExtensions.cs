using System.Reflection;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Extensions;
using NanoVideo.Desktop.ScriptProjects;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    internal IReadOnlyList<Assembly> ProjectEditorAssemblies { get; private set; } = [];
    internal event Action? ProjectEditorAssembliesChanged;
    internal string? ProjectEditorError { get; private set; }
    internal Task ProjectEditorLoading { get; private set; } = Task.CompletedTask;

    private void PublishProjectEditorAssemblies(IReadOnlyList<Assembly> assemblies)
    {
        ProjectEditorAssemblies = assemblies;
        ProjectEditorAssembliesChanged?.Invoke();
    }

    private DesktopExtensions extensions = new();
    private CancellationTokenSource? pendingEditors;
    private ScriptVersion? loadedEditorBuild;
    private ScriptAsset[] loadedEditorSources = [];
    private ProjectResource[] loadedEditorInputs = [];

    internal bool IsPluginPendingRestart(Guid id) =>
        File is { } project && host.LoadedEditorLibraries.TryGetValue((project.Path, id), out var digest) &&
        Document.Resources.FirstOrDefault(r => r.Id == id) is { } asset &&
        asset.Plugin?.ContentHash != digest;

    private void ClearProjectExtensions()
    {
        pendingEditors?.Cancel();
        pendingEditors = null;
        ProjectEditorError = null;
        loadedEditorBuild = null;
        loadedEditorSources = [];
        loadedEditorInputs = [];
        if (ProjectEditorAssemblies.Count > 0)
        {
            InstallProjectExtensions(new());
        }
    }

    private void RefreshProjectExtensions()
    {
        if (!trust.IsTrusted || File is not { } file || closing)
        {
            ClearProjectExtensions();
            return;
        }
        file = file with { Document = Document };
        var scripts = Document.Scripts;
        var resources = Document.Resources;
        var build = currentVersion;
        if (build is not null && !build.Matches(scripts, resources, Document.Graphs) ||
            build is null && ScriptVersion.RequiresCompilation(Document))
        {
            pendingEditors?.Cancel();
            return;
        }
        var inputs = resources.Where(r => ScriptAssemblyPlan.IsInput(r) || r.Extension == ".axaml").ToArray();
        if (loadedEditorBuild == build && loadedEditorSources.SequenceEqual(scripts) && loadedEditorInputs.SequenceEqual(inputs))
        {
            return;
        }
        pendingEditors?.Cancel();
        loadedEditorSources = scripts;
        loadedEditorInputs = inputs;
        loadedEditorBuild = build;
        var source = pendingEditors = new();
        ProjectEditorLoading = LoadProjectExtensionsAsync(file, build, source);
    }

    private async Task LoadProjectExtensionsAsync(ProjectFile file, ScriptVersion? build, CancellationTokenSource source)
    {
        var projectId = ProjectId;
        var generation = trust.Generation;
        bool Current() => !source.IsCancellationRequested && pendingEditors == source && !closing &&
            ProjectId == projectId && trust.IsTrusted && generation == trust.Generation;

        try
        {
            if (build?.EditorBuild.Success == false)
            {
                ProjectEditorError = build.EditorBuild.Message;
                return;
            }
            var prepared = await Task.Run(() => ProjectEditorBuild.Prepare(file, build, source.Token), source.Token);
            if (!Current())
            {
                return;
            }
            var candidate = prepared.Activate((id, hash) => host.LoadedEditorLibraries.TryAdd((file.Path, id), hash));
            if (!Current())
            {
                candidate.Dispose();
                return;
            }
            ProjectEditorError = null;
            InstallProjectExtensions(candidate);
        }
        catch (Exception error)
        {
            if (Current())
            {
                ProjectEditorError = error.Message;
                LogEditorMessage("Error", "Script", ProjectEditorError, stack: error.StackTrace);
            }
        }
        finally
        {
            if (pendingEditors == source)
            {
                pendingEditors = null;
            }
            source.Dispose();
        }
    }

    private void InstallProjectExtensions(DesktopExtensions candidate)
    {
        var previous = extensions;
        extensions = candidate;
        try
        {
            PublishProjectEditorAssemblies(candidate.Assemblies);
            ExtensionsChanged();
        }
        finally
        {
            previous.Dispose();
        }
    }
}
