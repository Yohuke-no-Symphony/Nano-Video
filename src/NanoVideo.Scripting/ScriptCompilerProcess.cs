using System.Diagnostics;
using System.Text;
using System.Text.Json;
using NanoVideo.Localization;

namespace NanoVideo.Scripting;

internal static class ScriptCompilerProcess
{
    internal const string ARGUMENT = "--compile-worker";

    internal static async Task<ScriptArtifact> RunAsync(ScriptCompileRequest request, CancellationToken token)
    {
        var name = typeof(ScriptCompilerProcess).Assembly.GetName().Name + (OperatingSystem.IsWindows() ? ".exe" : "");
        var executable = Path.Combine(AppContext.BaseDirectory, name);
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            ArgumentList = { ARGUMENT }
        };
        token.ThrowIfCancellationRequested();
        var workspace = Directory.CreateTempSubdirectory("NanoVideo-Compile-");
        try
        {
            using var process = Process.Start(start) ?? throw new IOException(LanguageCatalog.Get("ScriptWorkerStartFailed"));
            using var registration = token.Register(() =>
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // A completed build no longer needs cancellation.
                }
            });
            try
            {
                var errors = process.StandardError.ReadToEndAsync();
                var output = process.StandardOutput.ReadToEndAsync();
                await process.StandardInput.WriteAsync(JsonSerializer.Serialize(request with { Workspace = workspace.FullName }))
                    .ConfigureAwait(false);
                process.StandardInput.Close();
                await process.WaitForExitAsync().ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (process.ExitCode != 0)
                {
                    throw new IOException(await errors.ConfigureAwait(false));
                }
                var artifact = JsonSerializer.Deserialize<ScriptArtifact>(await output.ConfigureAwait(false));
                return artifact?.Build.Key == request.Key ? artifact :
                    throw new InvalidDataException(LanguageCatalog.Get("ScriptWorkerInvalidResponse"));
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync().ConfigureAwait(false);
                }
                token.ThrowIfCancellationRequested();
            }
        }
        finally
        {
            workspace.Delete(recursive: true);
        }
    }

    internal static async Task<int> ServeAsync()
    {
        try
        {
            var request = await JsonSerializer.DeserializeAsync<ScriptCompileRequest>(Console.OpenStandardInput())
                ?? throw new InvalidDataException();
            LanguageCatalog.Use(request.Language);
            var artifact = await ProjectScripts.BuildAssemblyAsync(request).ConfigureAwait(false);
            await JsonSerializer.SerializeAsync(Console.OpenStandardOutput(), artifact);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.GetBaseException().Message);
            return 1;
        }
    }
}
