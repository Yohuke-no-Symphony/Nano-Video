using System.Security.Cryptography;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class PluginLibraryTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-plugins-");

    [Fact]
    public void LibraryMetadataFollowsGuidAndRefreshesDetectionWithoutOverwritingUserConstraints()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Check"));
        var folder = Directory.CreateDirectory(Path.Combine(file.DirectoryPath, "Assets", "Codec"));
        var path = Path.Combine(folder.FullName, "Codec.dll");
        File.Copy(typeof(PluginLibraryTests).Assembly.Location, path);
        file = AssetDatabase.Refresh(file);
        var library = Assert.Single(file.Document.Resources, resource => resource.Name == "Codec.dll");
        var plugin = Assert.IsType<PluginImportSettings>(library.Plugin);
        Assert.True(plugin.Managed && plugin.AutoReference);
        Assert.Equal(typeof(PluginLibraryTests).Assembly.GetName().Name, plugin.AssemblyName);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))), plugin.ContentHash);
        var changed = plugin with { Cpu = "X64", OperatingSystem = "Linux", AutoReference = false };
        var document = file.Document with
        {
            Resources = file.Document.Resources.Select(item => item == library ? item with { Plugin = changed } : item).ToArray()
        };
        _ = AssetDatabase.SaveResources(file with { Document = document });
        Assert.Equal(changed, AssetDatabase.Refresh(file).Document.Resources.Single(item => item.Id == library.Id).Plugin);
        File.WriteAllBytes(path, [1, 2, 3]);
        var broken = AssetDatabase.Refresh(file).Document.Resources.Single(item => item.Id == library.Id);
        Assert.False(PluginLibraries.Matches(broken));
        Assert.Equal("Unknown", broken.Plugin!.BinaryCpu);
        Assert.Equal("X64", broken.Plugin.Cpu);
        Assert.False(broken.Plugin.AutoReference);
        Assert.NotEqual(changed.ContentHash, broken.Plugin.ContentHash);
    }

    [Fact]
    public void ForeignNativeHeadersAndUniversalBinariesAreInspectedWithoutLoading()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Check"));
        var folder = Directory.CreateDirectory(Path.Combine(file.DirectoryPath, "Assets", "Codec"));
        var elf = new byte[20];
        "\u007fELF"u8.CopyTo(elf);
        elf[18] = 62;
        File.WriteAllBytes(Path.Combine(folder.FullName, "libcodec.so"), elf);
        var fat = new byte[48];
        new byte[] { 0xca, 0xfe, 0xba, 0xbe, 0, 0, 0, 2, 1, 0, 0, 7 }.CopyTo(fat, 0);
        new byte[] { 1, 0, 0, 12 }.CopyTo(fat, 28);
        File.WriteAllBytes(Path.Combine(folder.FullName, "libcodec.dylib"), fat);
        var resources = AssetDatabase.Refresh(file).Document.Resources;
        var linux = Assert.Single(resources, resource => resource.Extension == ".so");
        var mac = Assert.Single(resources, resource => resource.Extension == ".dylib");
        Assert.True(PluginLibraries.IsNative(mac));
        Assert.True(PluginLibraries.Matches(mac, "macOS", "Arm64"));
        Assert.True(PluginLibraries.Matches(mac, "macOS", "X64"));
        Assert.False(PluginLibraries.Matches(mac, "Linux", "X64"));
        Assert.True(PluginLibraries.Matches(linux, "Linux", "X64"));
        Assert.False(PluginLibraries.Matches(linux, "Linux", "Arm64"));
    }

    [Fact]
    public async Task PackagesRetainVariantsButVersionSnapshotsFreezeOnlyMatchingRuntimeDependencies()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Check"));
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Test", "public class Test {}", []) { Path = "Assets/Test.cs" };
        var managed = new ProjectResource(Guid.NewGuid(), "Assets/Codec.dll")
        {
            Plugin = new() { Cpu = PluginLibraries.HostCpu }
        };
        var excluded = new ProjectResource(Guid.NewGuid(), "Assets/Other/Codec.dll")
        {
            Plugin = new() { Cpu = PluginLibraries.HostCpu == "X64" ? "Arm64" : "X64" }
        };
        var native = new ProjectResource(Guid.NewGuid(), "Assets/native.dll") { Plugin = new() { Managed = false } };
        var editor = new ProjectResource(Guid.NewGuid(), "Assets/Editor/editor.dll") { Plugin = new() { Managed = false } };
        var resources = new[] { managed, excluded, native, editor };
        foreach (var item in resources)
        {
            var path = Path.Combine(file.DirectoryPath, item.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, item.Id.ToByteArray());
        }
        var document = AssetFolders.IncludePaths(file.Document with { Scripts = [script], Resources = resources });
        file = file with { Document = document };
        var package = AssetPackage.Export(file, [script.Id], Path.Combine(root.FullName, "script.nvpackage"));
        Assert.Equal(excluded.Plugin, Assert.Single(package.Files, item => item.Id == excluded.Id).Plugin);
        Assert.Contains(package.Files, item => item.Id == native.Id);
        Assert.DoesNotContain(package.Files, item => item.Id == editor.Id);
        var versions = new ProjectVersions(file);
        var saved = await versions.SaveAsync("plugins");
        File.Delete(Path.Combine(file.DirectoryPath, native.Path));
        using var frozen = await versions.OpenAsync(saved.Id);
        var selected = frozen.File.Document.Resources;
        Assert.Contains(selected, item => item.Id == managed.Id);
        Assert.Contains(selected, item => item.Id == native.Id);
        Assert.DoesNotContain(selected, item => item.Id == editor.Id || item.Id == excluded.Id);
        Assert.Equal(native.Id.ToByteArray(), File.ReadAllBytes(Path.Combine(frozen.File.DirectoryPath, native.Path)));
    }

    public void Dispose() => root.Delete(true);
}
