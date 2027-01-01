using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace NanoVideo.Scripting;

public static class ScriptSdk
{
    private static readonly string marker = Path.Combine(AppContext.BaseDirectory, "compiler-sdk.json");
    private static readonly string? bundled = File.Exists(marker) || File.Exists(Path.Combine(AppContext.BaseDirectory, "System.Private.CoreLib.dll"))
        ? Path.GetFullPath(OperatingSystem.IsMacOS() ? "../Resources/dotnet" : "dotnet", AppContext.BaseDirectory)
        : null;
    private static readonly Lazy<string> version = new(SelectVersion);

    internal static string Version => version.Value;

    private static string SelectVersion()
    {
        if (bundled is null)
        {
            return typeof(ScriptSdk).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .Single(attribute => attribute.Key == "DevelopmentSdk").Value!;
        }
        // A damaged installation must surface a diagnostic without falling through to an unrelated SDK on PATH.
        var configured = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(marker))?.GetValueOrDefault("version");
        return System.Version.TryParse(configured, out _) ? configured : throw new InvalidDataException(marker);
    }

    private static string Host => bundled is null ? "dotnet" :
        Path.Combine(bundled, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");

    // MSBuild only evaluates a host-authored target. Neither directory imports, user projects, analyzers,
    // restore nor response files may run when inspecting untrusted sources.
    internal static (byte[] Image, byte[] Symbols) Emit(ScriptCompileRequest request, string[] sources)
    {
        var work = request.Workspace;
        var name = request.Name;
        var items = new XElement("ItemGroup");
        for (var i = 0; i < sources.Length; i++)
        {
            var script = request.Scripts[i];
            var file = $"{i}.cs";
            var path = (script.Path ?? $"{script.Label}.cs").Replace('"', '_').Replace('\r', '_').Replace('\n', '_');
            File.WriteAllText(Path.Combine(work, file), $"#line 1 \"{path}\"\n{sources[i]}", Encoding.UTF8);
            items.Add(new XElement("Input", new XAttribute("Include", file)));
        }
        foreach (var path in ScriptCompilation.Compiler.ReferenceFiles)
        {
            items.Add(new XElement("Library", new XAttribute("Include", Escape(path))));
        }
        for (var i = 0; i < request.References.Length; i++)
        {
            var file = $"reference{i}.dll";
            File.WriteAllBytes(Path.Combine(work, file), request.References[i].Image);
            items.Add(new XElement("Library", new XAttribute("Include", file)));
        }
        var project = new XElement("Project",
            new XElement("UsingTask", new XAttribute("TaskName", "Microsoft.CodeAnalysis.BuildTasks.Csc"),
                new XAttribute("AssemblyFile", "$(MSBuildToolsPath)/Roslyn/Microsoft.Build.Tasks.CodeAnalysis.dll")),
            items,
            new XElement("Target", new XAttribute("Name", "Build"),
                new XElement("Csc", new XAttribute("Sources", "@(Input)"), new XAttribute("References", "@(Library)"),
                    new XAttribute("OutputAssembly", name + ".dll"), new XAttribute("TargetType", "Library"),
                    new XAttribute("LangVersion", "14.0"), new XAttribute("NoConfig", true), new XAttribute("NoStandardLib", true),
                    new XAttribute("Deterministic", true), new XAttribute("EmitDebugInformation", true),
                    new XAttribute("DebugType", "portable"), new XAttribute("UseSharedCompilation", false),
                    new XAttribute("PathMap", "$(MSBuildProjectDirectory)=."))));
        Build(work, project, CancellationToken.None);
        return (File.ReadAllBytes(Path.Combine(work, name + ".dll")), File.ReadAllBytes(Path.Combine(work, name + ".pdb")));
    }

    /// <summary>Runs a host-authored compiler target with the same SDK used by project scripts.</summary>
    public static void Build(string work, XElement project, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        File.WriteAllText(Path.Combine(work, "global.json"), JsonSerializer.Serialize(new
        {
            sdk = new { version = Version, rollForward = "disable" }
        }));
        project.Save(Path.Combine(work, "Compile.proj"));
        var start = new ProcessStartInfo(Host)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = work,
            RedirectStandardError = true, RedirectStandardOutput = true,
            ArgumentList = { "msbuild", "Compile.proj", "-nologo", "-v:q", "-noAutoResponse", "-nr:false", "-m:1" }
        };
        foreach (var key in start.Environment.Keys.Where(k =>
            k.StartsWith("MSBUILD", StringComparison.OrdinalIgnoreCase) || k.StartsWith("DOTNET_", StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            start.Environment.Remove(key);
        }
        if (bundled is not null)
        {
            start.Environment["DOTNET_ROOT"] = bundled;
        }
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_GENERATE_ASPNET_CERTIFICATE"] = "false";
        start.Environment["DOTNET_NOLOGO"] = "1";
        start.Environment["DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE"] = "true";
        start.Environment["DOTNET_CLI_HOME"] = work;
        using var process = Process.Start(start) ?? throw new IOException(Host);
        var errors = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        using var cancellation = token.Register(() =>
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // The process exited before cancellation.
            }
        });
        process.WaitForExit();
        token.ThrowIfCancellationRequested();
        if (process.ExitCode != 0)
        {
            throw new InvalidDataException($"{output}\n{errors.GetAwaiter().GetResult()}".Trim());
        }
    }

    private static string Escape(string value)
    {
        foreach (var character in "%$@();'*?")
        {
            value = value.Replace(character.ToString(), $"%{(int)character:X2}");
        }
        return value;
    }
}
