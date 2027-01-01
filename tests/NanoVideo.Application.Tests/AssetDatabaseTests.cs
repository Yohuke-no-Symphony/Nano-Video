using System.Text.Json;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class AssetDatabaseTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-assets-");

    [Fact]
    public void NewProjectsAndCatalogImportsOwnIndependentAudio()
    {
        var settings = JsonSerializer.Deserialize<UserSettings>("""{"LinkAudio":true,"LinkOther":true}""");
        Assert.DoesNotContain("LinkAudio", JsonSerializer.Serialize(settings));
        Assert.DoesNotContain("LinkOther", JsonSerializer.Serialize(settings));
        var source = Path.Combine(root.FullName, "原声.wav");
        File.WriteAllText(source, "first");
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("默认复制"));
        file = AssetCatalog.Import(file, source);
        var first = Assert.Single(file.Document.Assets);
        Assert.StartsWith("Assets/", first.Path);
        var original = AssetCatalog.Resolve(file, first);
        File.WriteAllText(source, "second");
        Assert.Equal("first", File.ReadAllText(original));

        file = AssetCatalog.Import(file, source);
        var duplicate = file.Document.Assets[1];
        Assert.StartsWith("Assets/", duplicate.Path);
        Assert.NotEqual(first.Id, duplicate.Id);
        Assert.Equal("Assets/原声 2.wav", duplicate.Path);
        File.WriteAllText(AssetCatalog.Resolve(file, duplicate), "project");
        Assert.Equal("second", File.ReadAllText(source));
        File.Delete(source);
        var opened = ProjectStore.Open(ProjectStore.Persist(file).Path);
        Assert.Equal(["first", "project"], opened.Document.Assets.Select(a => File.ReadAllText(AssetCatalog.Resolve(opened, a))));
    }

    [Fact]
    public void ProjectMediaRejectsAbsolutePathsAndParentTraversal()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Owned"));
        var source = Path.Combine(root.FullName, "external.wav");
        File.WriteAllText(source, "original");
        var manifest = File.ReadAllBytes(file.Path);
        foreach (var path in new[] { source, "Assets/../../external.wav", "../external.wav" })
        {
            var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, path);
            var invalid = file with { Document = file.Document with { Assets = [asset] } };
            Assert.Throws<InvalidDataException>(() => AssetCatalog.Resolve(invalid, asset));
            Assert.Throws<InvalidDataException>(() => ProjectStore.Persist(invalid));
            Assert.Equal(manifest, File.ReadAllBytes(file.Path));
        }
        Assert.Equal("original", File.ReadAllText(source));
    }

    [Fact]
    public void FileInsideAssetsIsRegisteredOnceInItsOriginalFolder()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("原位登记"));
        var folder = Directory.CreateDirectory(Path.Combine(file.DirectoryPath, "Assets", "第一章")).FullName;
        var source = Path.Combine(folder, "声音.wav");
        File.WriteAllText(source, "data");
        file = AssetCatalog.Import(file, source);
        var audio = Assert.Single(file.Document.Assets);
        Assert.StartsWith("Assets/", audio.Path);
        Assert.Equal(source, AssetCatalog.Resolve(file, audio));
        Assert.Equal(Assert.Single(file.Document.Folders).Id, AssetFolders.FolderOf(file.Document, audio));
        file = AssetCatalog.Import(file, source);
        Assert.Equal(audio.Id, Assert.Single(file.Document.Assets).Id);
        Assert.Single(Directory.EnumerateFiles(file.DirectoryPath, "*.wav", SearchOption.AllDirectories));
        Assert.True(File.Exists(source + ".meta"));
    }

    [Fact]
    public void InvalidExternalMediaDoesNotWriteCopiesOrOverwriteOrphanMetadata()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("收集"));
        var source = Path.Combine(root.FullName, "声音.wav");
        var score = Path.Combine(root.FullName, "事件.nvasset");
        File.WriteAllText(source, "first");
        File.WriteAllText(score, """{"TypeId":"NanoVideo.EventScore","Data":{"DurationSeconds":1,"TrackNames":[],"Notes":[],"BarCount":1,"Tempos":[{"Tick":0,"MicrosecondsPerQuarter":600000.0}]}}""");
        var assets = Path.Combine(file.DirectoryPath, "Assets");
        var orphan = Path.Combine(assets, "声音.wav.meta");
        File.WriteAllText(orphan, "keep");
        var before = Directory.GetFiles(assets).Order().ToArray();
        File.WriteAllText(score, "{}");
        Assert.Throws<NotSupportedException>(() => AssetCatalog.Import(file, score));
        Assert.Equal(before, Directory.GetFiles(assets).Order().ToArray());
        Assert.Empty(file.Document.Assets);
        Assert.Equal("keep", File.ReadAllText(orphan));
        Assert.Equal("first", File.ReadAllText(source));
    }

    [Fact]
    public void CopyImportReservesBothNamesAcrossCaseDifferencesAndOrphanSidecars()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("重名保护"));
        var external = Path.Combine(root.FullName, "Scene.wav");
        var first = Path.Combine(file.DirectoryPath, "Assets", "scene.WAV");
        var orphan = Path.Combine(file.DirectoryPath, "Assets", "SCENE 2.wav.meta");
        File.WriteAllText(first, "existing");
        File.WriteAllText(orphan, "orphan");
        File.WriteAllText(external, "external");
        file = AssetCatalog.Import(file, external);
        var imported = Assert.Single(file.Document.Assets);
        Assert.Equal("Assets/Scene 3.wav", imported.Path);
        Assert.True(File.Exists(AssetCatalog.Resolve(file, imported) + ".meta"));
        Assert.Equal("existing", File.ReadAllText(first));
        Assert.Equal("orphan", File.ReadAllText(orphan));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void OldProjectsCannotBeReadOrOverwritten(int version)
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("旧工程"));
        Assert.Equal(1, file.Document.FormatVersion);
        var original = File.ReadAllText(file.Path).Replace("\"FormatVersion\": 1", $"\"FormatVersion\": {version}");
        File.WriteAllText(file.Path, original);
        Assert.Throws<InvalidDataException>(() => ProjectStore.Open(file.Path));
        Assert.Throws<InvalidDataException>(() => ProjectStore.Save(file));
        Assert.Equal(original, File.ReadAllText(file.Path));
    }

    [Fact]
    public void MixedFolderMoveAndExternalEditKeepIdsAndTimelineEntry()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("混排"));
        var assets = Path.Combine(file.DirectoryPath, "Assets");
        Assert.Empty(Directory.GetDirectories(assets));
        var path = Directory.CreateDirectory(Path.Combine(assets, "第一章")).FullName;
        foreach (var name in new[] { "A.cs", "B.hlsl", "library.hlsli", "picture.jpg", "font.ttf", "font.ttc", "font.otf", "help.txt" })
        {
            File.WriteAllText(Path.Combine(path, name), "/* " + name + " */");
        }
        var draft = file.Document with { Width = 1280 };
        file = AssetDatabase.Refresh(file with { Document = draft }, reloadDocuments: false);
        Assert.Equal(1280, file.Document.Width);
        var folder = Assert.Single(file.Document.Folders);
        Assert.Equal(2, file.Document.Scripts.Length);
        Assert.Equal(5, file.Document.Resources.Length);
        Assert.All(file.Document.Resources, resource => Assert.Equal(folder.Id, AssetFolders.FolderOf(file.Document, resource)));
        Assert.All(Directory.EnumerateFiles(path).Where(name => !name.EndsWith(".meta")),
            name => Assert.True(File.Exists(name + ".meta")));
        var picture = Assert.Single(file.Document.Assets);
        var old = file.Document.Scripts.Single(s => s.Kind == "Shader");
        file = ProjectStore.Persist(file);
        var destination = Path.Combine(assets, "第二章");
        Directory.Move(path, destination);
        File.Move(path + ".meta", destination + ".meta");
        File.WriteAllText(Path.Combine(destination, "B.hlsl"), "/* edited */");
        File.WriteAllText(Path.Combine(destination, "picture.jpg"), "changed");
        var timeline = Path.Combine(file.DirectoryPath, file.Document.Timelines.Single().Path);
        var relocated = Path.Combine(destination, "动态.nvtimeline");
        File.Move(timeline, relocated);
        File.Move(timeline + ".meta", relocated + ".meta");
        var opened = ProjectStore.Open(relocated);
        Assert.Equal("动态", opened.Document.TimelineName);
        Assert.Equal(folder.Id, Assert.Single(opened.Document.Folders).Id);
        Assert.Equal(picture.Id, Assert.Single(opened.Document.Assets).Id);
        Assert.Equal("/* edited */", opened.Document.Scripts.Single(s => s.Id == old.Id).Source);
        Assert.Equal(1280, opened.Document.Width);
        Assert.All(opened.Document.Resources, r => Assert.StartsWith("Assets/第二章/", r.Path));
        var copy = ProjectCreationService.Create(root.FullName, opened.Document with { Name = "另存" }, opened);
        Assert.Equal("/* font.otf */", File.ReadAllText(Path.Combine(copy.DirectoryPath, "Assets/第二章/font.otf")));
        Assert.Equal(file.Document.Resources.Select(r => r.Id), ProjectStore.Open(copy.Path).Document.Resources.Select(r => r.Id));
    }

    [Fact]
    public void ConflictAndDuplicateSidecarDoNotOverwriteFiles()
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("冲突"));
        var path = Path.Combine(file.DirectoryPath, "Assets", "common.hlsli");
        File.WriteAllText(path, "v1");
        file = ProjectStore.Persist(AssetDatabase.Refresh(file));
        var resource = Assert.Single(file.Document.Resources);
        var modified = file with { Document = file.Document with { Resources = [resource with { Source = "unsaved" }] } };
        File.WriteAllText(path, "external");
        Assert.Throws<IOException>(() => AssetDatabase.SaveResources(modified));
        Assert.Throws<IOException>(() => AssetDatabase.Refresh(modified));
        Assert.Equal("external", File.ReadAllText(path));
        var second = Path.Combine(file.DirectoryPath, "Assets", "second.hlsli");
        File.Copy(path, second);
        File.Copy(path + ".meta", second + ".meta");
        Assert.Throws<InvalidDataException>(() => AssetDatabase.Refresh(file));
        Assert.Equal(File.ReadAllText(path + ".meta"), File.ReadAllText(second + ".meta"));
    }

    [Fact]
    public void TemplateCopiesTransitiveMaterialIncludeFontAndTextureReferences()
    {
        var style = new ProjectResource(Guid.NewGuid(), "Assets/Title/style.nvstyle");
        var font = new ProjectResource(Guid.NewGuid(), "Assets/Title/sans.otf");
        var shader = new ScriptAsset(Guid.NewGuid(), "Shader", "pixel", "#include \"shared.hlsli\"", [])
        {
            Path = "Assets/Title/pixel.hlsl"
        };
        var include = new ProjectResource(Guid.NewGuid(), "Assets/Title/shared.hlsli", "float intensity = 2;");
        var material = new ProjectResource(Guid.NewGuid(), "Assets/Title/shine.nvmat");
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("片头"));
        Directory.CreateDirectory(Path.Combine(file.DirectoryPath, "Assets/Title"));
        File.WriteAllText(Path.Combine(file.DirectoryPath, font.Path), "font data");
        var image = Path.Combine(root.FullName, "sample.png");
        File.WriteAllText(image, "texture data");
        file = AssetCatalog.Import(file, image);
        var texture = file.Document.Assets.Single().Id;
        style = style with { Source = JsonSerializer.Serialize(new TextStyleAsset(style.Id, new() { FontAssetId = font.Id })) };
        material = material with { Source = JsonSerializer.Serialize(new MaterialAsset(material.Id, shader.Id)
        {
            Textures = new() { ["Background"] = texture }
        }) };
        var clip = new Clip(Guid.NewGuid(), "片头", ClipKind.Text, 0, 5)
        {
            Text = new("文字") { StyleId = style.Id },
            Effects = [new(Guid.NewGuid(), Guid.Empty) { Material = new(material.Id) }]
        };
        var document = file.Document with
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "标题", TrackKind.Standard) { Clips = [clip] }] },
            Scripts = [shader], Resources = [style, font, include, material]
        };
        file = ProjectStore.Persist(file with { Document = document });
        Assert.True(ProjectReferences.UsesAsset(file.Document, texture));
        Assert.Throws<InvalidDataException>(() => ScriptAssets.Delete(file.Document, shader.Id));
        var catalog = new LibraryCatalog(root.FullName);
        var template = catalog.OpenTimelineTemplate(catalog.SaveTemplate("样式模板", file));
        var target = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("目标"));
        for (var i = 0; i < 2; i++)
        {
            target = template.CreateTimeline(target);
            var added = target.Document.Sequence.Tracks.Single().Clips.Single();
            var resources = target.Document.Resources.ToDictionary(r => r.Id);
            var copiedStyle = JsonSerializer.Deserialize<TextStyleAsset>(resources[added.Text!.StyleId!.Value].Source)!;
            Assert.NotEqual(style.Id, copiedStyle.Id);
            var copiedFont = resources[copiedStyle.Style.FontAssetId!.Value];
            Assert.Equal("font data", File.ReadAllText(Path.Combine(target.DirectoryPath, copiedFont.Path)));
            var copiedMaterial = JsonSerializer.Deserialize<MaterialAsset>(resources[added.Effects.Single().Material!.MaterialId].Source)!;
            Assert.NotEqual(material.Id, copiedMaterial.Id);
            Assert.Contains(target.Document.Assets, a => a.Id == copiedMaterial.Textures["Background"]);
            Assert.NotEqual(texture, copiedMaterial.Textures["Background"]);
            var copiedShader = target.Document.Scripts.Single(s => s.Id == copiedMaterial.ShaderId);
            Assert.Contains("intensity", ShaderIncludes.Expand(target.Document.Resources, copiedShader.Path!, copiedShader.Source));
        }
        Assert.Equal(8, ProjectStore.Open(target.Path).Document.Resources.Length);
    }

    public void Dispose() => root.Delete(true);
}
