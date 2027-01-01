using System.Diagnostics;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Scripting;

namespace NanoVideo.Pipeline;

// A compile may overlap import and snapshot creation only when its complete inputs are immutable in memory.
internal sealed class ExportScriptPreparation : IAsyncDisposable
{
    private readonly CancellationTokenSource? stop;
    private readonly Task<ProjectScripts>? pending;
    private double compileMs;

    internal ExportScriptPreparation(ProjectFile project, bool eligible, CancellationToken token)
    {
        if (!eligible || project.Document.Resources.Any(ScriptAssemblyPlan.IsInput))
        {
            return;
        }
        var sources = project.Document.Scripts.Where(s => !s.IsEditorOnly && s.Kind != "Shader").ToArray();
        if (sources.Length == 0 || sources.Any(s => s.Path is null))
        {
            return;
        }
        stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        pending = Task.Run(() =>
        {
            var start = Stopwatch.GetTimestamp();
            var result = ProjectScripts.CompileProject(sources, [], null, true, stop.Token, project.CacheProjectDirectory,
                overlapEmission: true);
            compileMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            return result;
        }, stop.Token);
    }

    internal async Task<bool?> ValidateAsync(VersionSnapshot snapshot, CancellationToken token)
    {
        var file = snapshot.File;
        var scripts = file.Document.Scripts.Where(script => !script.IsEditorOnly).ToArray();
        if (!scripts.Any(script => script.Kind != "Shader"))
        {
            return null;
        }
        var wait = Stopwatch.GetTimestamp();
        var profile = snapshot.FreezeProfile;
        var candidate = pending is null ? null : await pending.ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (candidate is not null && candidate.MatchesRuntime(file.Document))
        {
            profile.RuntimeOverlapped = true;
            profile.RuntimeCompileMs = compileMs;
        }
        else
        {
            // Referenced assemblies must be read from the isolated snapshot, including for historical jobs.
            var start = Stopwatch.GetTimestamp();
            candidate = await Task.Run(() => ProjectScripts.CompileProject(scripts, file.Document.Resources,
                resource => File.ReadAllBytes(AssetDisk.Resolve(file.DirectoryPath, resource.Path)), true,
                token, file.CacheProjectDirectory, overlapEmission: true), token).ConfigureAwait(false);
            profile.RuntimeCompileMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        profile.RuntimeWaitMs = Stopwatch.GetElapsedTime(wait).TotalMilliseconds;
        if (!candidate.Success)
        {
            throw new InvalidDataException(candidate.Message);
        }
        return candidate.FromCache;
    }

    public async ValueTask DisposeAsync()
    {
        if (stop is not null)
        {
            await stop.CancelAsync().ConfigureAwait(false);
            await ((Task)pending!).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            stop.Dispose();
        }
    }
}
