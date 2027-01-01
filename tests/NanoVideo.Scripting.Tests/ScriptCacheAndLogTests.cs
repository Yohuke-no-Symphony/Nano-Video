using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit.Abstractions;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting.Tests;

public sealed class ScriptCacheAndLogTests(ITestOutputHelper output)
{
    private const string STAR = """
        using NanoVideo.Core.Frames;
        using NanoVideo.Scripting;
        [NodeMenu("Project/Star")]
        public sealed class Star
        {
            [Output("value", "Process")]
            public double Value { get; set; }
            public void Evaluate(FrameContext frame)
            {
                Debug.Log("start");
                Helper.Record(frame.FrameIndex);
                Debug.LogError("reported");
                Value = System.Environment.ProcessId;
            }
        }
        """;
    private const string HELPER = """
        using NanoVideo.Scripting;
        public static class Helper
        {
            public static void Record(long frame) => Debug.LogWarning(frame);
        }
        """;

    [Fact]
    public async Task ProjectArtifactsAreLocalVerifiedAndRebuiltAfterDeletion()
    {
        var root = Directory.CreateTempSubdirectory("NanoVideo-ScriptCache-");
        try
        {
            var file = new ScriptAsset(Guid.NewGuid(), "Code", "Helper", HELPER, []) { Path = "Assets/Helper.cs" };
            ProjectScripts Build() => ProjectScripts.CompileProject([file], [], null, true, projectDirectory: root.FullName);
            var first = Build();
            Assert.True(first.Success, first.Message);
            Assert.False(first.FromCache);
            var cache = Path.Combine(root.FullName, "Caches", "ScriptAssemblies");
            var directory = Path.Combine(cache, first.CacheKey);
            var symbols = Path.Combine(directory, "Project.pdb");
            Assert.Equal(symbols, first.DebugSymbolsFor(file.Id));
            Assert.Equal(symbols, first.DebugSymbolsPath);
            Assert.False(Directory.Exists(Path.Combine(UserDataDirectory.Current, "ScriptCache", first.CacheKey)));

            var encoded = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(file));
            var probe = $$"""
                var script = System.Text.Json.JsonSerializer.Deserialize<NanoVideo.Core.Projects.ScriptAsset>(
                    System.Convert.FromBase64String("{{encoded}}"));
                var build = NanoVideo.Scripting.ProjectScripts.CompileProject([script], [], null, true,
                    projectDirectory: {{JsonSerializer.Serialize(root.FullName)}});
                return build.FromCache && build.CacheKey == "{{first.CacheKey}}" ? 1 : 0;
                """;
            await using var worker = new ScriptWorkerClient();
            var result = await worker.ExecuteAsync(probe, new(0, new(60)), TimeSpan.FromSeconds(15));
            Assert.True(result.Success, string.Join(", ", result.Diagnostics.Select(d => d.Message)));
            Assert.Equal(1, result.Value);

            var dll = Path.Combine(directory, "Project.dll");
            var original = File.ReadAllBytes(dll);
            File.WriteAllBytes(dll, [1, 2, 3]);
            // A checksum supplied by the project cannot authenticate a replacement DLL.
            using var checksum = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (var name in new[] { "analysis.json", "Project.dll", "Project.pdb" })
            {
                checksum.AppendData(SHA256.HashData(File.ReadAllBytes(Path.Combine(directory, name))));
            }
            File.WriteAllBytes(Path.Combine(directory, "checksum"), checksum.GetHashAndReset());
            Assert.False(Build().FromCache);
            Assert.Equal(original, File.ReadAllBytes(dll));
            Assert.True(Build().FromCache);
            Directory.Delete(cache, recursive: true);
            Assert.Null(first.DebugSymbolsFor(file.Id));
            Assert.False(Build().FromCache);
            Assert.True(Build().FromCache);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public void PruningOnlyRemovesVerifiedObsoleteProjectAssemblies()
    {
        var root = Directory.CreateTempSubdirectory("NanoVideo-Prune-");
        try
        {
            var kept = new ScriptAsset(Guid.NewGuid(), "Code", "Helper", HELPER, []) { Path = "Assets/Helper.cs" };
            var removed = new ScriptAsset(Guid.NewGuid(), "Code", "Star", STAR, []) { Path = "Assets/Star.cs" };
            ProjectScripts Build(params ScriptAsset[] scripts) =>
                ProjectScripts.CompileProject(scripts, [], null, true, projectDirectory: root.FullName);
            var old = Build(kept, removed);
            var current = Build(kept);
            Assert.True(old.Success && current.Success);
            var deleted = new HashSet<Guid> { removed.Id };
            var oldDirectory = Path.GetDirectoryName(old.DebugSymbolsPath!)!;
            var extra = Path.Combine(oldDirectory, "unrelated.txt");
            File.WriteAllText(extra, "keep");
            Assert.Equal(0, ProjectScripts.PruneDeletedScripts(root.FullName, deleted));
            Assert.Equal("keep", File.ReadAllText(extra));
            File.Delete(extra);
            var checksum = Path.Combine(oldDirectory, "checksum");
            var valid = File.ReadAllBytes(checksum);
            File.WriteAllBytes(checksum, [0]);
            Assert.Equal(0, ProjectScripts.PruneDeletedScripts(root.FullName, deleted));
            Assert.True(File.Exists(old.DebugSymbolsPath));
            File.WriteAllBytes(checksum, valid);
            Assert.Equal(1, ProjectScripts.PruneDeletedScripts(root.FullName, deleted));
            Assert.False(Directory.Exists(oldDirectory));
            Assert.True(File.Exists(current.DebugSymbolsPath));
            Assert.True(Build(kept).FromCache);
            Assert.Equal(0, ProjectScripts.PruneDeletedScripts(root.FullName, deleted));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public void LinkedScriptCacheCannotRedirectCompiledOutputs()
    {
        var root = Directory.CreateTempSubdirectory("NanoVideo-ScriptCache-");
        try
        {
            var cache = root.CreateSubdirectory("Caches");
            var other = root.CreateSubdirectory("Other");
            try
            {
                Directory.CreateSymbolicLink(Path.Combine(cache.FullName, "ScriptAssemblies"), other.FullName);
            }
            catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows())
            {
                return;
            }
            var file = new ScriptAsset(Guid.NewGuid(), "Code", "Helper", HELPER, []) { Path = "Assets/Helper.cs" };
            var build = ProjectScripts.CompileProject([file], [], null, true, projectDirectory: root.FullName);
            Assert.True(build.Success, build.Message);
            Assert.False(build.FromCache);
            Assert.Null(build.DebugSymbolsFor(file.Id));
            Assert.Empty(other.EnumerateFileSystemInfos());
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task RepeatedBuildsAndAnotherProcessReadTheSameArtifactsAndWorkerKeepsOneAssembly()
    {
        const string NODE = """
            using NanoVideo.Core.Frames;
            using NanoVideo.Scripting;
            [NodeMenu("Test/First")]
            public sealed class First
            {
                [Output("value", "Counter")]
                public double Value { get; set; }
                public void Evaluate(FrameContext frame) => Value = Counter.Next();
            }
            """;
        ScriptAsset[] scripts =
        [
            new(Guid.NewGuid(), "Code", "First", NODE, []) { Path = "Assets/First.cs" },
            new(Guid.NewGuid(), "Code", "Second", NODE.Replace("First", "Second"), []) { Path = "Assets/Second.cs" },
            new(Guid.NewGuid(), "Code", "Counter",
                "public static class Counter { private static int total; public static int Next() => ++total; }", [])
                { Path = "Assets/Shared/Counter.cs" }
        ];
        var timer = Stopwatch.StartNew();
        var build = ProjectScripts.Compile(scripts);
        var first = timer.Elapsed.TotalMilliseconds;
        Assert.True(build.Success, build.Message);
        Assert.False(build.FromCache);
        var directory = Path.Combine(UserDataDirectory.Current, "ScriptCache", build.CacheKey);
        try
        {
            var artifacts = new[] { "Project.dll", "Project.pdb", "analysis.json", "checksum" }
                .Select(name => new FileInfo(Path.Combine(directory, name))).ToArray();
            var timestamps = artifacts.Select(file => file.LastWriteTimeUtc).ToArray();
            Assert.All(artifacts, file => Assert.True(file.Length > 0));
            var elapsed = new double[20];
            for (var i = 0; i < elapsed.Length; i++)
            {
                timer.Restart();
                var next = ProjectScripts.Compile(scripts);
                elapsed[i] = timer.Elapsed.TotalMilliseconds;
                Assert.True(next.FromCache);
                Assert.Equal(build.CacheKey, next.CacheKey);
                Assert.Equal(build.Analysis(scripts[0].Id).Ports, next.Analysis(scripts[0].Id).Ports);
            }
            Array.Sort(elapsed);
            output.WriteLine($"3 files, fresh {first:F3} ms; 20 hits min {elapsed[0]:F3}, median {(elapsed[9] + elapsed[10]) / 2:F3}, max {elapsed[^1]:F3} ms.");
            output.WriteLine(string.Join(", ", artifacts.Select(a => $"{a.Name} {a.Length} bytes")));

            var encoded = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(scripts));
            var probe = $$"""
                var files = System.Text.Json.JsonSerializer.Deserialize<NanoVideo.Core.Projects.ScriptAsset[]>(
                    System.Convert.FromBase64String("{{encoded}}"));
                var build = NanoVideo.Scripting.ProjectScripts.Compile(files);
                return build.FromCache && build.CacheKey == "{{build.CacheKey}}" ? 1 : 0;
                """;
            var timeout = TimeSpan.FromSeconds(10);
            await using var worker = new ScriptWorkerClient();
            var result = await worker.ExecuteAsync(probe, new(0, new(60)), timeout);
            Assert.True(result.Success, string.Join(", ", result.Diagnostics.Select(d => d.Message)));
            Assert.Equal(1, result.Value);
            Assert.Equal(timestamps, artifacts.Select(file => File.GetLastWriteTimeUtc(file.FullName)));

            worker.SetProject(build);
            for (var frame = 0; frame < 20; frame++)
            {
                var value = await worker.ExecuteAsync("", new(frame, new(60)), timeout, scriptId: scripts[frame % 2].Id);
                Assert.True(value.Success);
                Assert.Equal(frame + 1, value.Value);
            }
            Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies(), a => a.GetName().Name == "NanoVideo.Project");
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [Fact]
    public async Task PortableSymbolsAndAnalysisSurviveCacheHitAndOnlyWorkerLoadsTheAssembly()
    {
        var node = new ScriptAsset(Guid.NewGuid(), "Code", "Star", STAR, []) { Path = "Assets/Module/Star.cs" };
        var helper = new ScriptAsset(Guid.NewGuid(), "Code", "Helper", HELPER, []) { Path = "Assets/Shared/Helper.cs" };
        var compiled = ProjectScripts.Compile([node, helper]);
        Assert.True(compiled.Success, compiled.Message);
        Assert.False(compiled.FromCache);
        var cached = ProjectScripts.Compile([node, helper]);
        Assert.Equal(compiled.CacheKey, cached.CacheKey);
        Assert.True(cached.FromCache);
        Assert.Equal(compiled.Analysis(node.Id).Ports, cached.Analysis(node.Id).Ports);
        Assert.Equal("Project/Star", cached.Scripts[0].MenuPath);
        Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies(), a => a.GetName().Name == "NanoVideo.Project");
        var logs = new List<ScriptLog>();
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(cached);
        worker.ScriptLogged += logs.Add;
        var result = await worker.ExecuteAsync("", new(23, new(60)), TimeSpan.FromSeconds(10), scriptId: node.Id);
        Assert.True(result.Success, string.Join(", ", result.Diagnostics.Select(d => d.Message)));
        Assert.NotEqual((double)Environment.ProcessId, result.Value);
        Assert.Equal(["Log", "Warning", "Error"], logs.Select(log => log.Level));
        Assert.Equal(["start", "23", "reported"], logs.Select(log => log.Message));
        Assert.Equal(node.Id, logs[0].ScriptId);
        Assert.Equal(node.Path, logs[0].Path);
        Assert.Equal(10, logs[0].Line);
        Assert.Equal(helper.Id, logs[1].ScriptId);
        Assert.Equal(helper.Path, logs[1].Path);
        Assert.Equal(4, logs[1].Line);
        Assert.Contains("Star.Evaluate", logs[1].StackTrace);
        Assert.All(logs, log => Assert.Equal(23, log.FrameIndex));
        Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies(), a => a.GetName().Name == "NanoVideo.Project");
    }

    [Theory]
    [InlineData("Project.dll")]
    [InlineData("Project.pdb")]
    [InlineData("analysis.json")]
    [InlineData("checksum")]
    public void DamagedCacheFilesForceRebuildBeforeReuse(string fileName)
    {
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Helper", HELPER, []) { Path = "Assets/Helper.cs" };
        var first = ProjectScripts.Compile([script]);
        var folder = Path.Combine(UserDataDirectory.Current, "ScriptCache", first.CacheKey);
        try
        {
            var path = Path.Combine(folder, fileName);
            var original = File.ReadAllBytes(path);
            Assert.True(File.ReadAllBytes(Path.Combine(folder, "Project.pdb")).AsSpan().StartsWith("BSJB"u8));
            File.WriteAllBytes(path, [0]);
            var rebuilt = ProjectScripts.Compile([script]);
            Assert.True(rebuilt.Success);
            Assert.False(rebuilt.FromCache);
            Assert.Equal(original, File.ReadAllBytes(path));
            Assert.True(ProjectScripts.Compile([script]).FromCache);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void ChangesToSourceOrPathInvalidateCacheAndAnErrorNeverReplacesTheSuccessfulBuild()
    {
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Helper", HELPER, []) { Path = "Assets/Helper.cs" };
        var first = ProjectScripts.Compile([script]);
        Assert.NotEqual(first.CacheKey, ProjectScripts.Compile([script with { Source = HELPER + " " }]).CacheKey);
        Assert.NotEqual(first.CacheKey, ProjectScripts.Compile([script with { Path = "Assets/new.cs" }]).CacheKey);
        var broken = script with { Source = HELPER.Replace("Debug.LogWarning(frame)", "Missing(frame)") };
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var failed = ProjectScripts.Compile([broken]);
            Assert.False(failed.Success);
            Assert.False(failed.FromCache);
            Assert.NotEqual(first.CacheKey, failed.CacheKey);
            Assert.Single(failed.Diagnostics, issue => issue.Id == "CS0103");
        }
        var restored = ProjectScripts.Compile([script]);
        Assert.True(restored.Success);
        Assert.True(restored.FromCache);
        Assert.Equal(first.CacheKey, restored.CacheKey);
    }

    [Fact]
    public async Task ContinuousLogsDoNotRenewTimeoutAndCrashKeepsEarlierMessages()
    {
        const string SOURCE = """
            if (frame.FrameIndex == 0)
            {
                while (true)
                {
                    Debug.Log("busy");
                    System.Threading.Thread.Sleep(10);
                }
            }
            if (frame.FrameIndex == 1)
            {
                Debug.Log("leaving");
                Environment.Exit(34);
            }
            return 7;
            """;
        await using var worker = new ScriptWorkerClient();
        var logs = new List<ScriptLog>();
        worker.ScriptLogged += logs.Add;
        var timeout = TimeSpan.FromSeconds(10);
        var initial = await worker.ExecuteAsync(SOURCE, new(2, new(60)), timeout);
        Assert.True(initial.Success);
        var busy = worker.ExecuteAsync(SOURCE, new(0, new(60)), TimeSpan.FromMilliseconds(400));
        await Assert.ThrowsAsync<TimeoutException>(() => busy.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(busy.IsCompleted);
        Assert.NotEmpty(logs);
        Assert.All(logs, log =>
        {
            Assert.Equal(5, log.Line);
            Assert.Equal("busy", log.Message);
        });
        logs.Clear();
        var exited = await worker.ExecuteAsync(SOURCE, new(1, new(60)), timeout);
        Assert.False(exited.Success);
        Assert.Equal("leaving", Assert.Single(logs).Message);
        var next = await worker.ExecuteAsync(SOURCE, new(2, new(60)), timeout);
        Assert.Equal(7, next.Value);
        Assert.Single(logs);
    }
}
