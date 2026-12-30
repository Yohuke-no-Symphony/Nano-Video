using System.Text;
using System.Text.Json;
using Avalonia.Headless.XUnit;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Desktop.Assets;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class EditorAssetPlanTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-editor-assets-");

    [AvaloniaFact]
    public void ReviewIsReadOnlyAndTheBatchRestoresFilesAndIdentitiesAsOneChange()
    {
        var file = Create(("text.txt", "old"), ("move.dat", "payload"), ("copy.csv", "name,value"), ("old.xml", "<data/>"));
        var text = Find(file, "text.txt");
        var move = Find(file, "move.dat");
        var copy = Find(file, "copy.csv");
        var delete = Find(file, "old.xml");
        var initial = Capture(file);
        var folderId = Guid.NewGuid();
        var newId = Guid.NewGuid();
        var plan = new EditorAssetPlan(file,
        [
            new(EditorAssetOperation.CreateFolder, folderId, "Assets/新建"),
            new(EditorAssetOperation.CreateText, newId, "Assets/新建/data.json", "{\"value\":1}"),
            new(EditorAssetOperation.SaveText, text.Id, Text: "new"),
            new(EditorAssetOperation.Move, move.Id, "Assets/新建/moved.dat"),
            new(EditorAssetOperation.Copy, copy.Id, "Assets/新建/second.csv"),
            new(EditorAssetOperation.Delete, delete.Id)
        ]);
        Assert.Contains("Assets/新建/moved.dat", plan.Summary);
        Assert.Contains("{\"value\":1}", plan.Summary);
        Check(initial, file);

        var (result, history) = plan.Apply();
        var applied = file with { Document = result };
        var after = Capture(applied);
        var db = AssetDatabase.Open(applied);
        Assert.Equal(folderId, db.AssetPathToGUID("Assets/新建"));
        Assert.Equal("new", db.ReadAllText(text.Id));
        Assert.Equal("payload", db.ReadAllText(move.Id));
        Assert.Equal("Assets/新建/moved.dat", db.GetAssetPath(move.Id));
        Assert.Null(db.GetAssetInfo(delete.Id));
        Assert.NotEqual(copy.Id, db.AssetPathToGUID("Assets/新建/second.csv"));
        Assert.Equal("name,value", db.ReadAllText("Assets/新建/second.csv"));
        Assert.Equal(1, db.ReadJson<Dictionary<string, int>>(newId)!["value"]);
        var refreshed = AssetDatabase.Refresh(applied);
        Assert.Equal(move.Id, Find(refreshed, "moved.dat").Id);
        var change = new ProjectChange(file.Document, result);
        for (var cycle = 0; cycle < 2; cycle++)
        {
            var restored = history.Restore(applied with { Document = change.Restore(applied.Document, true) }, true);
            Check(initial, restored);
            applied = history.Restore(restored with { Document = change.Restore(restored.Document, false) }, false);
            Check(after, applied);
        }
    }

    [AvaloniaFact]
    public void ConflictsAndNonEmptyFoldersRollBackWithoutTouchingForeignFiles()
    {
        var file = Create(("data.txt", "first"));
        var id = Find(file, "data.txt").Id;
        var plan = new EditorAssetPlan(file,
        [
            new(EditorAssetOperation.CreateFolder, Guid.NewGuid(), "Assets/D"),
            new(EditorAssetOperation.SaveText, id, Text: "second"),
            new(EditorAssetOperation.CreateText, Guid.NewGuid(), "Assets/taken.txt", "x")
        ]);
        var occupied = Full(file, "taken.txt");
        File.WriteAllText(occupied, "external");
        var conflict = Capture(file);
        Assert.Throws<IOException>(() => plan.Apply());
        Check(conflict, file);
        File.Delete(occupied);
        var (result, history) = plan.Apply();
        var additional = Full(file, "D/external.txt");
        File.WriteAllText(additional, "do not remove");
        conflict = Capture(file);
        Assert.Throws<IOException>(() => history.Restore(file, true));
        Check(conflict, file);
        File.Delete(additional);
        var restored = history.Restore(file, true);
        var data = Full(file, "data.txt");
        var time = File.GetLastWriteTimeUtc(data);
        File.WriteAllText(data, "other", new UTF8Encoding(true));
        File.SetLastWriteTimeUtc(data, time);
        Assert.Throws<IOException>(() => history.Restore(restored with { Document = result }, false));
        Assert.Equal("other", File.ReadAllText(data));
    }

    [AvaloniaFact]
    public void RechecksContentAndRejectsMismatchedMetadataBeforeReview()
    {
        var file = Create(("previous.txt", "old"));
        var id = Find(file, "previous.txt").Id;
        var path = Full(file, "previous.txt");
        var edit = new EditorAssetEdit(EditorAssetOperation.Delete, id);
        var plan = new EditorAssetPlan(file, [edit]);
        var time = File.GetLastWriteTimeUtc(path);
        File.WriteAllText(path, "new", new UTF8Encoding(true));
        File.SetLastWriteTimeUtc(path, time);
        Assert.Throws<IOException>(() => plan.Apply());
        Assert.Equal("new", File.ReadAllText(path));
        File.WriteAllText(path + ".meta", JsonSerializer.Serialize(new { Id = Guid.NewGuid(), Kind = "Resource" }));
        Assert.Throws<InvalidDataException>(() => new EditorAssetPlan(file, [edit]));
        Assert.True(File.Exists(path));
    }

    [AvaloniaFact]
    public void ReferenceByPathProtectsDataAgainstDeletionAndMove()
    {
        var file = Create(("config.txt", "input"), ("Lookup.cs", """
            using NanoVideo.Core.Frames;
            public class Lookup
            {
                public void Evaluate(FrameContext frame)
                {
                    _ = frame.AssetDatabase.ReadAllText("Assets/config.txt");
                }
            }
            """));
        var id = Find(file, "config.txt").Id;
        Assert.Contains(id, ResourceReferences.DrawDependencies(file.Document, Assert.Single(file.Document.Scripts).Id));
        var before = Capture(file);
        Assert.Throws<InvalidDataException>(() => new EditorAssetPlan(file, [new(EditorAssetOperation.Delete, id)]));
        Assert.Throws<InvalidDataException>(() => new EditorAssetPlan(file, [new(EditorAssetOperation.Move, id, "Assets/new.txt")]));
        var moved = file.Document with { Resources = [Find(file, "config.txt") with { Path = "Assets/new.txt" }] };
        Assert.Throws<InvalidDataException>(() => AssetOperations.Apply(file, moved));
        AssetRelations.CheckRemoval(file.Document, file.Document with { Scripts = [], Resources = [] });
        Check(before, file);
    }

    [AvaloniaFact]
    public void RejectsInvalidDestinationsAndMixedAssetKinds()
    {
        var file = Create(("config.txt", "input"));
        var id = Find(file, "config.txt").Id;
        var before = Capture(file);
        foreach (var path in new[] { "/tmp/file.txt", "Assets/../file.txt", "Assets/NoParent/file.txt", "Assets/.hidden",
            "Assets/created.cs", "Assets/generated.nvgraph", "Assets/out.txt.meta" })
        {
            Assert.Throws<InvalidDataException>(() => new EditorAssetPlan(file,
                [new(EditorAssetOperation.CreateText, Guid.NewGuid(), path, "proposal")]));
        }
        Assert.Throws<InvalidDataException>(() => new EditorAssetPlan(file,
            [new(EditorAssetOperation.Move, id, "Assets/Invalid.cs")]));
        Check(before, file);
    }

    [AvaloniaFact]
    public void NoImplicitShaderRewriteAndNoExecutableChanges()
    {
        var file = Create(("main.hlsl", "#include \"input.hlsli\""), ("input.hlsli", "float Value;"),
            ("sample.sh", "echo untouched"));
        var include = Find(file, "input.hlsli");
        var executable = Find(file, "sample.sh");
        var initial = Capture(file);
        Assert.Throws<InvalidDataException>(() => new EditorAssetPlan(file,
            [new(EditorAssetOperation.Move, include.Id, "Assets/new.hlsli")]));
        Assert.Throws<InvalidDataException>(() => new EditorAssetPlan(file,
            [new(EditorAssetOperation.Delete, include.Id)]));
        Assert.Throws<InvalidDataException>(() => new EditorAssetPlan(file,
            [new(EditorAssetOperation.SaveText, executable.Id, Text: "altered")]));
        Assert.Throws<InvalidDataException>(() => new EditorAssetPlan(file,
            [new(EditorAssetOperation.Copy, executable.Id, "Assets/copy.sh")]));
        Assert.Throws<InvalidDataException>(() => new EditorAssetPlan(file,
            [new(EditorAssetOperation.Delete, executable.Id)]));
        Check(initial, file);
        var plan = new EditorAssetPlan(file,
            [new(EditorAssetOperation.Copy, include.Id, "Assets/copy.hlsli")]);
        var (result, history) = plan.Apply();
        Assert.Equal(initial[Full(file, "input.hlsli")], File.ReadAllBytes(Full(file, "copy.hlsli")));
        var applied = file with { Document = result };
        Assert.Equal("float Value;", AssetDatabase.Open(applied).ReadAllText("Assets/copy.hlsli"));
        history.Restore(file, true);
        Check(initial, file);
    }

    private ProjectFile Create(params (string Name, string Text)[] entries)
    {
        var file = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Editor"));
        foreach (var (name, text) in entries)
        {
            File.WriteAllText(Full(file, name), text, new UTF8Encoding(true));
        }
        return AssetDatabase.Refresh(file);
    }

    private static string Full(ProjectFile file, string name) => Path.Combine(file.DirectoryPath, "Assets", name);

    private static ProjectResource Find(ProjectFile file, string name) =>
        file.Document.Resources.Single(item => item.Name == name);

    private static Dictionary<string, byte[]> Capture(ProjectFile file) =>
        Directory.GetFiles(Full(file, ""), "*", SearchOption.AllDirectories).ToDictionary(path => path, File.ReadAllBytes);

    private static void Check(Dictionary<string, byte[]> expected, ProjectFile file)
    {
        var actual = Capture(file);
        Assert.Equal(expected.Keys.Order(), actual.Keys.Order());
        foreach (var (path, bytes) in expected)
        {
            Assert.Equal(bytes, actual[path]);
        }
    }

    public void Dispose() => root.Delete(true);
}
