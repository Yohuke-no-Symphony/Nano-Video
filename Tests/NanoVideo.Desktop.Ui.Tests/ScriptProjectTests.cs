using System.Diagnostics;
using System.Xml.Linq;
using Avalonia.Headless.XUnit;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ScriptProjectTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("vm-script-");

    [Fact]
    public void ShaderCompilationPreservesPortLabelsByIdentity()
    {
        var shader = Script("Shader");
        var custom = shader with { Ports = shader.Ports.Select(port => port with { Name = port.Id }).Reverse().ToArray() };
        var version = ScriptVersion.Compile([custom], TestContext.Current.CancellationToken);
        Assert.True(version.Success);
        Assert.Equal(shader.Ports.Select(port => port.Id), Assert.Single(version.Scripts).Ports.Select(port => port.Name));
    }

    [Fact]
    public async Task BuildsStandaloneSdkProjectWithMixedScriptsAndIdeNames()
    {
        var scripts = new[] { Script("Code"), Script("Draw"), Script("Code", true), Script("Draw", true), Script("Shader") };
        var file = Project("工程 甲", scripts);
        var doc = AssetFolders.Create(file.Document, AssetFolders.ScriptRoot, "振幅");
        doc = AssetFolders.Create(doc, doc.Folders[0].Id, "混合");
        doc = AssetFolders.MoveScript(doc, scripts[3].Id, doc.Folders[1].Id);
        file = file with { Document = doc };
        var path = ScriptWorkspace.Export(file);
        Assert.True(Path.IsPathFullyQualified(path));
        Assert.Equal(ScriptWorkspace.ProjectPath(file), path);
        var root = Path.GetDirectoryName(path)!;
        var project = XDocument.Load(path);
        var links = project.Descendants("Compile").Select(item => (string)item.Attribute("Link")!).ToArray();
        Assert.Equal(4, links.Length);
        Assert.Equal(4, links.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains("振幅/混合/C# 绘制.cs", links);
        Assert.EndsWith(".sksl", (string)Assert.Single(project.Descendants("None")).Attribute("Include")!);
        Assert.True(File.Exists(Path.Combine(root, "lib", "NanoVideo.Core.dll")));
        Assert.True(File.Exists(Path.Combine(root, "lib", "NanoVideo.Scripting.dll")));
        Assert.Empty(ScriptWorkspace.ReadChanges(file));
        File.WriteAllText(Path.Combine(root, "other.cs"), "this file is deliberately not in the project");
        await BuildAsync(path);
        Assert.True(File.Exists(Path.Combine(root, "bin", "Release", "net10.0", "NanoVideo.Scripts.dll")));
    }

    [Fact]
    public async Task DirectProjectBuildsSharedHelpersAndTracksRenamesBySource()
    {
        var id = Guid.NewGuid();
        var script = new ScriptAsset(id, "Code", "计算", ScriptLanguage.CreateClass("Code", "计算", id)
            .Replace("Energy * Energy", "Energy * Common.Formula.Factor"), NodeCatalog.Create("Code", 0, 0).Ports);
        var file = ProjectCreationService.Create(folder.FullName,
            ProjectDocument.CreateDefault("脚本工程") with { Scripts = [script] });
        var directory = Directory.CreateDirectory(Path.Combine(file.DirectoryPath, "Assets", "Scripts", "共享"));
        var helper = Path.Combine(directory.FullName, "Formula.cs");
        File.WriteAllText(helper, "namespace Common; public static class Formula { public static double Factor => 4; }");
        file = ScriptFiles.Refresh(file);
        var build = ProjectScripts.Compile(file.Document.Scripts, TestContext.Current.CancellationToken);
        Assert.True(build.Success, build.Message);
        Assert.Equal(id, Assert.Single(build.Scripts, s => s.IsNode).Id);
        var shared = Assert.Single(build.Scripts, s => !s.IsNode);
        var project = ScriptWorkspace.Export(file);
        Assert.Equal(Path.ChangeExtension(file.Path, ".csproj"), project);
        Assert.Contains("Assets/Scripts/共享/Formula.cs",
            XDocument.Load(project).Descendants("Compile").Select(item => (string?)item.Attribute("Include")));
        await BuildAsync(project);
        var moved = Path.Combine(directory.FullName, "Constants.cs");
        File.Move(helper, moved);
        file = ScriptFiles.Refresh(file);
        Assert.Equal(moved, ScriptWorkspace.SourceFile(file, shared.Id));
        File.Delete(moved);
        file = ScriptFiles.Refresh(file);
        Assert.True(Assert.Single(file.Document.Scripts, s => s.Id == shared.Id).Missing);
        Assert.False(ProjectScripts.Compile(file.Document.Scripts, TestContext.Current.CancellationToken).Success);
        _ = ProjectStore.Persist(file);
        Assert.False(File.Exists(moved));
    }

    private static async Task BuildAsync(string path)
    {
        var root = Path.GetDirectoryName(path)!;
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            ArgumentList = { "build", path, "-c", "Release", "--disable-build-servers", "--nologo", "-p:NuGetAudit=false" }
        };
        using var process = Process.Start(start)!;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var errors = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            Assert.True(process.ExitCode == 0, await output + await errors);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(true);
            }
        }
    }

    [Fact]
    public void ReimportReadsOnlyChangedFilesAndRebuildsPortsWithoutExecutingCode()
    {
        var numeric = Script("Code");
        var draw = Script("Draw", true);
        var shader = Script("Shader");
        var file = Project("原作", numeric, draw, shader);
        ScriptWorkspace.Export(file);
        var path = ScriptWorkspace.SourceFile(file, numeric.Id);
        var modified = File.ReadAllText(path).Replace("Energy * Energy", "Energy * 3")
            .Replace("\"energy\", \"Energy\"", "\"amp\", \"振幅\"");
        File.WriteAllText(path, modified);
        var changed = Assert.Single(ScriptWorkspace.ReadChanges(file));
        Assert.Equal(numeric.Id, changed.Id);
        Assert.Equal("amp", changed.Ports[0].Id);
        Assert.Equal("振幅", changed.Ports[0].Name);
        Assert.DoesNotContain("namespace", changed.Source);
        Assert.Contains("Energy * 3", changed.Source);
        Assert.Throws<IOException>(() => ScriptWorkspace.Export(file));
        Assert.Equal(modified, File.ReadAllText(path));
        file = file with { Document = ScriptAssets.Update(file.Document, changed) };
        ScriptWorkspace.Export(file);
        Assert.Empty(ScriptWorkspace.ReadChanges(file));
        var drawPath = ScriptWorkspace.SourceFile(file, draw.Id);
        File.WriteAllText(drawPath, File.ReadAllText(drawPath).Replace(".75 * energy", ".50 * energy"));
        var layer = Assert.Single(ScriptWorkspace.ReadChanges(file));
        Assert.Equal(draw.Source.Replace(".75 * energy", ".50 * energy"), layer.Source);
        Assert.Equal(draw.Ports, layer.Ports);
        var shaderPath = ScriptWorkspace.SourceFile(file, shader.Id);
        File.WriteAllText(shaderPath, "half4 main(float2 p) { return half4(1); }");
        Assert.Equal(2, ScriptWorkspace.ReadChanges(file).Length);
        File.WriteAllText(shaderPath, "invalid shader");
        Assert.Throws<InvalidDataException>(() => ScriptWorkspace.ReadChanges(file));
        File.WriteAllText(shaderPath, shader.Source);
        File.WriteAllText(path, modified.Replace("Energy * 3", "Missing"));
        Assert.Contains("CS0103", Assert.Throws<InvalidDataException>(() => ScriptWorkspace.ReadChanges(file)).Message);
    }

    [AvaloniaFact]
    public void DetectsBothSidedConflictsAndPreservesUserProjectEditsBeforeWritingAnySource()
    {
        var a = Script("Code", true);
        var b = Script("Shader");
        var file = Project("冲突", a, b);
        var csproj = ScriptWorkspace.Export(file);
        var path = ScriptWorkspace.SourceFile(file, a.Id);
        var shader = ScriptWorkspace.SourceFile(file, b.Id);
        var original = File.ReadAllText(path);
        var local = Project("冲突", a with { Source = "return 7;" }, b with { Source = b.Source + "\n// 本地" });
        File.AppendAllText(shader, "\n// 外部");
        var originalLanguage = UiLanguage.Current;
        try
        {
            foreach (var pack in UiLanguage.Packs)
            {
                UiLanguage.Use(pack.LanguageID);
                var conflict = Assert.Throws<IOException>(() => ScriptWorkspace.ReadChanges(local));
                Assert.Equal(string.Format(pack.Strings["ScriptSyncConflict"], b.Label, shader), conflict.Message);
            }
        }
        finally
        {
            UiLanguage.Use(originalLanguage);
        }
        Assert.Throws<IOException>(() => ScriptWorkspace.Export(local));
        Assert.Equal(original, File.ReadAllText(path));
        Assert.EndsWith("外部", File.ReadAllText(shader));
        File.WriteAllText(shader, b.Source);
        File.AppendAllText(csproj, "\n<!-- 手动引用 -->");
        Assert.Throws<IOException>(() => ScriptWorkspace.Export(local));
        Assert.EndsWith("手动引用 -->", File.ReadAllText(csproj));
        Assert.Equal(original, File.ReadAllText(path));
        File.Delete(shader);
        Assert.Throws<FileNotFoundException>(() => ScriptWorkspace.ReadChanges(local));
    }

    [Fact]
    public void SameFolderProjectsAreIndependentAndEditedScriptsKeepTheirPathsAcrossRenames()
    {
        var a = Script("Code", true);
        var b = Script("Draw");
        var file = Project("甲", a, b);
        var second = Project("乙", a);
        Assert.Empty(ScriptWorkspace.ReadChanges(file));
        var csproj = ScriptWorkspace.Export(file);
        Assert.NotEqual(csproj, ScriptWorkspace.Export(second));
        var original = ScriptWorkspace.SourceFile(file, a.Id);
        var retained = ScriptWorkspace.SourceFile(file, b.Id);
        var root = Path.GetDirectoryName(csproj)!;
        var settings = Directory.CreateDirectory(Path.Combine(root, ".idea")).FullName;
        var userFile = Path.Combine(settings, "user.xml");
        File.WriteAllText(userFile, "untouched");
        var label = "../坏/$([abc])&#;@(x)%(m)";
        file = Project("甲", a with { Label = label, Source = "return 5;" });
        ScriptWorkspace.Export(file);
        Assert.Equal(original, ScriptWorkspace.SourceFile(file, a.Id));
        Assert.Contains("return 5;", File.ReadAllText(original));
        Assert.Equal("untouched", File.ReadAllText(userFile));
        Assert.True(File.Exists(retained));
        var compile = Assert.Single(XDocument.Load(csproj).Descendants("Compile"));
        Assert.DoesNotMatch("[/@$%();&]", (string)compile.Attribute("Link")!);
        Assert.Empty(ScriptWorkspace.ReadChanges(file));
        Assert.DoesNotContain("return 5;", File.ReadAllText(ScriptWorkspace.SourceFile(second, a.Id)));
    }

    [Theory]
    [InlineData("Code", false)]
    [InlineData("Code", true)]
    [InlineData("Draw", false)]
    [InlineData("Draw", true)]
    [InlineData("Shader", false)]
    public void PortableScriptRoundTripsWithoutOverwritingAnExistingFile(string kind, bool legacy)
    {
        var script = Script(kind, legacy);
        var path = Path.Combine(folder.FullName, kind == "Shader" ? "独立.sksl" : "独立.cs");
        Assert.Equal(path, ScriptWorkspace.ExportScript(script, path));
        var copy = ScriptWorkspace.ImportScript(path);
        Assert.NotEqual(script.Id, copy.Id);
        Assert.Equal(script.Source, copy.Source);
        Assert.Equal(script.Kind, copy.Kind);
        Assert.Equal(script.Ports, copy.Ports);
        Assert.Equal("独立", copy.Label);
        File.WriteAllText(path, "outside");
        Assert.Throws<IOException>(() => ScriptWorkspace.ExportScript(script, path));
        Assert.Equal("outside", File.ReadAllText(path));
        ScriptWorkspace.ExportScript(script, path, overwrite: true);
        Assert.Equal(script.Source, ScriptWorkspace.ImportScript(path).Source);
    }

    [Fact]
    public void AcceptsStandaloneMembersAndOlderBodiesWithExplicitKind()
    {
        var path = Path.Combine(folder.FullName, "绘图.cs");
        var draw = Script("Draw");
        File.WriteAllText(path, draw.Source);
        Assert.Equal(draw.Kind, ScriptWorkspace.ImportScript(path).Kind);
        File.WriteAllText(path, Script("Draw", true).Source);
        Assert.Equal(draw.Kind, ScriptWorkspace.ImportScript(path, "Draw").Kind);
        File.WriteAllText(path, "public sealed class MyNode\n{\n" + draw.Source + "\n}");
        Assert.Equal(draw.Source, ScriptWorkspace.ImportScript(path).Source);
    }

    [Fact]
    public void DamagedSyncStateAndUntrackedFilesDoNotBecomeManaged()
    {
        var script = Script("Code");
        var file = Project("记录", script);
        var path = ScriptWorkspace.SourceFile(file, script.Id);
        var root = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(root);
        File.WriteAllText(path, "外部文件");
        Assert.Throws<IOException>(() => ScriptWorkspace.Export(file));
        Assert.Equal("外部文件", File.ReadAllText(path));
        File.Delete(path);
        ScriptWorkspace.Export(file);
        var state = Path.Combine(root, ".nanovideo-sync.json");
        File.WriteAllText(state, "{}");
        Assert.Throws<InvalidDataException>(() => ScriptWorkspace.Export(file));
        Assert.Equal("{}", File.ReadAllText(state));
        File.WriteAllText(state, "invalid");
        Assert.Throws<InvalidDataException>(() => ScriptWorkspace.ReadChanges(file));
        Assert.Throws<InvalidDataException>(() => ScriptWorkspace.Export(file));
    }

    [Fact]
    public void RefusesLinkedWorkspaceAndReferenceDirectoriesAndLinkedTargets()
    {
        var script = Script("Code");
        var file = Project("链接", script);
        var path = ScriptWorkspace.SourceFile(file, script.Id);
        var root = Path.GetDirectoryName(path)!;
        var other = Directory.CreateDirectory(Path.Combine(folder.FullName, "外部")).FullName;
        try
        {
            Directory.CreateSymbolicLink(root, other);
        }
        catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows())
        {
            Assert.Skip("此 Windows 用户没有创建符号链接的权限。");
        }
        Assert.Throws<IOException>(() => ScriptWorkspace.Export(file));
        Assert.Empty(Directory.EnumerateFileSystemEntries(other));
        Directory.Delete(root);
        Directory.CreateDirectory(root);
        var lib = Path.Combine(root, "lib");
        Directory.CreateSymbolicLink(lib, other);
        Assert.Throws<IOException>(() => ScriptWorkspace.Export(file));
        Assert.Empty(Directory.EnumerateFileSystemEntries(other));
        Directory.Delete(lib);
        ScriptWorkspace.Export(file);
        var target = Path.Combine(other, "original.cs");
        File.Move(path, target);
        File.CreateSymbolicLink(path, target);
        var original = File.ReadAllText(target);
        var local = Project("链接", script with { Source = "return 8;" });
        Assert.Throws<IOException>(() => ScriptWorkspace.Export(local));
        Assert.Throws<IOException>(() => ScriptWorkspace.ExportScript(script, path, overwrite: true));
        Assert.Throws<IOException>(() => ScriptWorkspace.ReadChanges(file));
        Assert.Equal(original, File.ReadAllText(target));
        File.Delete(target);
        Assert.Throws<IOException>(() => ScriptWorkspace.Export(file));
        Assert.False(File.Exists(target));
    }

    private ProjectFile Project(string name, params ScriptAsset[] scripts)
    {
        var doc = ProjectDocument.CreateDefault(name) with { Scripts = scripts };
        return new(Path.Combine(folder.FullName, name + ".nvproj"), doc);
    }

    private static ScriptAsset Script(string kind, bool legacy = false)
    {
        var node = NodeCatalog.Create(kind, 0, 0);
        var text = legacy || kind == "Shader" ? node.Source : ScriptLanguage.DefaultSource(kind);
        return new(node.Id, node.Kind, node.Label, text, node.Ports);
    }

    public void Dispose() => folder.Delete(true);
}
