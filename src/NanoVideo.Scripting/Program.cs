using System.Text;
using System.Text.Json;
using NanoVideo.Localization;

namespace NanoVideo.Scripting;

internal static class Program
{
    internal const string WORKER_ARGUMENT = "--script-worker";

    private static async Task<int> Main(string[] args)
    {
        if (args is [ScriptCompilerProcess.ARGUMENT])
        {
            return await ScriptCompilerProcess.ServeAsync();
        }
        if (args is ["--compiler-probe"])
        {
            var source = new Core.Projects.ScriptAsset(Guid.NewGuid(), "Code", "Probe", "return energy + 0.5;", []);
            var compiledProbe = ProjectScripts.Compile([source]);
            if (!compiledProbe.Success)
            {
                Console.Error.WriteLine(compiledProbe.Message);
                return 1;
            }
            await using var client = new ScriptWorkerClient();
            client.SetProject(compiledProbe);
            var probe = await client.ExecuteAsync("", new(0, new(30)), 1.25, TimeSpan.FromSeconds(30), scriptId: source.Id);
            return probe.Success && probe.Value == 1.75 ? 0 : 1;
        }
        if (args is not [WORKER_ARGUMENT])
        {
            return 2;
        }

        // Reserve child process pipes for the protocol. Console calls from nodes must leave the next frame and response intact.
        using var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
        using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        Console.SetIn(TextReader.Null);
        Console.SetOut(TextWriter.Null);
        Console.SetError(TextWriter.Null);
        var writer = TextWriter.Synchronized(output);
        var assets = new WorkerAssets(input, writer);
        CompiledScript? current = null;
        CompiledProject? project = null;
        var revision = -1L;
        try
        {
            while (await input.ReadLineAsync() is { } line)
            {
                ScriptResult result;
                try
                {
                    var request = JsonSerializer.Deserialize<ScriptRequest>(line)
                        ?? throw new InvalidDataException(LanguageCatalog.Get("ScriptMissingRequest"));
                    if (request.LanguageId is { } language && language != LanguageCatalog.Current)
                    {
                        LanguageCatalog.Use(language);
                    }
                    if (request.Artifact is not null)
                    {
                        var previous = project;
                        project = new CompiledProject(request.Artifact);
                        revision = request.Revision;
                        previous?.Dispose();
                    }
                    if (request.ScriptId.HasValue && (project is null || request.Revision != revision))
                    {
                        throw new InvalidDataException(LanguageCatalog.Get("ScriptWorkerInvalidResponse"));
                    }
                    if (request.ScriptId is null && current?.Source != request.Source)
                    {
                        var next = new CompiledScript(request.Source);
                        current?.Dispose();
                        current = next;
                    }
                    result = Execute(request, project, current, writer, assets);
                    if (request.HistoryOnly)
                    {
                        result = result.ForHistory();
                    }
                }
                catch (Exception exception)
                {
                    result = ScriptResult.Failure("VM1000", exception.GetBaseException().Message);
                }
                string response;
                try
                {
                    response = ScriptResponse.Serialize(result);
                }
                catch (Exception error) when (result.Changes is not null && error is ArgumentException or JsonException)
                {
                    // A nested style from user code may contain unserializable values. Keep subsequent requests running.
                    var invalid = ScriptResult.Failure("VM2023", LanguageCatalog.Get("ScriptEditorToolResult"));
                    response = JsonSerializer.Serialize(new ScriptResponse(Result: invalid));
                }
                await output.WriteLineAsync(response);
            }
            return 0;
        }
        finally
        {
            current?.Dispose();
            project?.Dispose();
        }
    }

    private static ScriptResult Execute(ScriptRequest request, CompiledProject? project, CompiledScript? current,
        TextWriter output, WorkerAssets assets)
    {
        var following = request.Following;
        if (following is { Length: > 0 })
        {
            if (request.ScriptId is not { } script || request.Component is not { } inputs || project is null ||
                request.Simulation is not null || request.Editor is not null || request.Inspector is not null ||
                request.Preview is not null)
            {
                throw new InvalidDataException(LanguageCatalog.Get("ScriptWorkerInvalidResponse"));
            }
            var first = new ComponentCall(script, request.Frame, inputs);
            if (!first.CanShareRequest(first, project.Build) ||
                following.Any(call => !call.CanShareRequest(first, project.Build)))
            {
                throw new InvalidDataException(LanguageCatalog.Get("ScriptWorkerInvalidResponse"));
            }
        }
        for (var index = 0;; index++)
        {
            var logs = new ScriptLogSession(request, request.ScriptId.HasValue ? project?.Build : null,
                request.ScriptId.HasValue ? 0 : current!.PrefixLines, output);
            ScriptResult result;
            using (logs)
            {
                try
                {
                    result = assets.Execute(index == 0 ? request : request with { Directory = null }, project, current);
                }
                catch (Exception exception)
                {
                    var failure = exception.GetBaseException();
                    var log = logs.Write("Error", failure.Message, new System.Diagnostics.StackTrace(failure, true));
                    result = new(null, [],
                    [
                        new("VM1000", failure.Message, log.Line, log.Column, true)
                        {
                            ScriptId = log.ScriptId, FilePath = log.Path, ComponentId = log.ComponentId, ObjectId = log.ObjectId
                        }
                    ]);
                }
            }
            result = result with
            {
                Compilation = request.ScriptId.HasValue ? project?.Build.Key : null,
                WorkerProcessId = Environment.ProcessId
            };
            // Log callbacks can cancel evaluation. Let the host process events before sending remaining components.
            if (following is null || index >= following.Length || !result.Success || logs.HasOutput)
            {
                return result;
            }
            // Track the completed prefix one item at a time to identify the instance responsible for a crash or timeout.
            output.WriteLine(ScriptResponse.Serialize(result, index + 1));
            var next = following[index];
            request = request with { ScriptId = next.ScriptId, Frame = next.Frame, Component = next.Inputs };
        }
    }
}
