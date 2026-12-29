using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Studio;
using SkiaSharp;
using static NanoVideo.Desktop.Automation.McpInputs;

namespace NanoVideo.Desktop.Automation;

internal sealed partial class McpDesktopAutomation
{
    partial void RegisterMediaTools()
    {
        Register("import_media", McpAccess.Job,
            "Add media only. Supply one local path or a paths array, plus mode copy or link. Place clips separately.",
            Schema("""
                {"paths":{"type":"array","items":{"type":"string"},"minItems":1},"path":{"type":"string"},
                 "folderId":{"type":"string"},"mode":{"enum":["copy","link"]},"dryRun":{"type":"boolean"}}
                """, "mode"), ManageFilesAsync);
        Register("relink_media", McpAccess.Job, "Replace a media source while preserving its ID and existing timeline clips.",
            Schema("""
                {"assetId":{"type":"string"},"path":{"type":"string"},"mode":{"enum":["copy","link"]},
                 "dryRun":{"type":"boolean"}}
                """, "assetId", "path"), ManageFilesAsync);
        Register("collect_media", McpAccess.Job,
            "Preview linked media collection using dryRun, then collect and save with confirmSave. Save other edits first.",
            Schema("""{"dryRun":{"type":"boolean"},"confirmSave":{"type":"boolean"}}"""), ManageFilesAsync);
        Register("timeline_create", McpAccess.Job,
            "Create and save an independent timeline without activating it. Save existing edits first.",
            Schema("""{"name":{"type":"string"},"folderId":{"type":"string"},"dryRun":{"type":"boolean"}}""",
                "name"), ManageFilesAsync);
        Register("timeline_duplicate", McpAccess.Job,
            "Copy a timeline independently or keep its shared definitions. The active timeline stays unchanged.",
            Schema("""
                {"timelineId":{"type":"string"},"name":{"type":"string"},"folderId":{"type":"string"},
                 "mode":{"enum":["independent","linked"]},"dryRun":{"type":"boolean"}}
                """, "timelineId", "name", "mode"), ManageFilesAsync);
    }

    private static async Task<object> ManageFilesAsync(McpCall call)
    {
        var file = call.Studio.File ?? throw new McpFailure("project_not_open", "Select an open project.");
        var save = call.Name is "collect_media" or "timeline_create" or "timeline_duplicate";
        var dryRun = Flag(call.Args, "dryRun");
        if (save && call.Studio.Modified && !dryRun)
        {
            throw new McpFailure("unsaved_changes", "Save outstanding changes before writing the project files.",
                new { saveScope = "project", file.Path });
        }
        if (TimelineFiles.HasExternalChanges(file))
        {
            ProjectWritePlan.CheckRecovery(file);
            throw new McpFailure("external_changes", "Refresh external changes before continuing.");
        }
        try
        {
            var folder = OptionalId(call.Args, "folderId") ?? AssetFolders.Root;
            if (!AssetFolders.All(file.Document).Any(f => f.Id == folder))
            {
                throw new McpFailure("invalid_reference", "Unknown asset folder.", new { folderId = folder });
            }
            call.Report(.05, "preflight");
            return call.Name is "timeline_create" or "timeline_duplicate"
                ? await WriteTimelineAsync(call, file, folder, dryRun)
                : await BindMediaAsync(call, file, folder, dryRun, save);
        }
        catch (ProjectRecoveryException error)
        {
            throw Recovery(error);
        }
        catch (FileNotFoundException error)
        {
            throw new McpFailure("missing_media", error.Message, new { path = error.FileName });
        }
        catch (Exception error) when (error is InvalidDataException or NotSupportedException or ArgumentException or JsonException)
        {
            throw new McpFailure("invalid_reference", error.Message);
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException)
        {
            throw new McpFailure("external_changes", error.Message);
        }
    }

    private static async Task<object> WriteTimelineAsync(McpCall call, ProjectFile file, Guid folder, bool dryRun)
    {
        var document = file.Document;
        var args = call.Args;
        var copy = call.Name == "timeline_duplicate";
        var name = Text(args, "name");
        var original = copy ? Id(args, "timelineId") : (Guid?)null;
        if (copy && !document.Timelines.Any(t => t.Id == original))
        {
            throw new McpFailure("invalid_reference", "Unknown source timeline.", new { timelineId = original });
        }
        var linked = copy && Text(args, "mode") switch
        {
            "independent" => false, "linked" => true, _ => throw Invalid("mode")
        };
        var next = TimelineFiles.Create(document, name, original, AssetFolders.RelativePath(document, folder), linked);
        var line = next.Timelines.Single(t => t.Id == next.TimelineId);
        var path = TimelineFiles.Resolve(file.DirectoryPath, line.Path, ".nvtimeline");
        if (Path.Exists(path) || Path.Exists(path + ".meta"))
        {
            throw new McpFailure("external_changes", "Choose a new timeline name.", new { path });
        }
        CompositionGraph.Validate(next);
        var shared = AssetRelations.Dependencies(next, line.Id).Distinct()
            .Where(id => document.Graphs.Any(g => g.Id == id) || document.Resources.Any(r => r.Id == id) ||
                document.Scripts.Any(s => s.Id == id) || document.Timelines.Any(t => t.Id == id) ||
                document.Assets.Any(a => a.Id == id)).ToArray();
        Guid? editId = null;
        if (!dryRun)
        {
            call.Report(.35, "staging");
            call.Check();
            editId = await call.Studio.PublishStructureAsync(file, next, "HistoryMcp", () => call.EnterCommit(), call.Token);
        }
        return new
        {
            dryRun, saveScope = "project", saved = !dryRun, editId, scope = new { kind = "project" },
            timelineId = line.Id, activeTimelineId = call.Studio.Document.TimelineId, name, path, linked,
            sharedIds = shared, manifest = file.Path, createdFiles = new[] { path, path + ".meta" }
        };
    }

    private static async Task<object> BindMediaAsync(McpCall call, ProjectFile file, Guid folder, bool dryRun, bool save)
    {
        var args = call.Args;
        var bindings = new MediaBindingPlan(file);
        var mode = OptionalText(args, "mode");
        if (mode is not (null or "copy" or "link"))
        {
            throw Invalid("mode");
        }
        if (save)
        {
            var missing = file.Document.Assets.Where(a => a.Linked && !File.Exists(a.Path))
                .Select(a => new { assetId = a.Id, a.Path }).ToArray();
            if (missing.Length != 0)
            {
                throw new McpFailure("missing_media", "Relink unavailable sources before collecting.", new { missing });
            }
            bindings.Collect();
        }
        else if (call.Name == "import_media")
        {
            if (mode is null)
            {
                throw Invalid("mode");
            }
            foreach (var source in ImportPaths(args))
            {
                call.Token.ThrowIfCancellationRequested();
                bindings.Import(source, mode == "link", folder);
            }
        }
        else
        {
            var id = Id(args, "assetId");
            var asset = file.Document.Assets.SingleOrDefault(a => a.Id == id) ??
                throw new McpFailure("invalid_reference", "Unknown media asset.", new { assetId = id });
            bindings.Relink(asset, LocalPath(args, "path"), mode is null ? asset.Linked : mode == "link");
        }
        var media = bindings.Items.ToArray();
        for (var i = 0; i < media.Length; i++)
        {
            var asset = media[i];
            if (bindings.Reused.Contains(asset.Id))
            {
                continue;
            }
            call.Report(.1 + .35 * i / media.Length, "validating");
            var path = bindings.Copies.GetValueOrDefault(asset.Id) ?? AssetCatalog.Resolve(file, asset);
            var info = await SourceMediaInfo.ReadAsync(file, asset with { Linked = true, Path = path }, call.Token);
            if (asset.Kind == AssetKind.Image)
            {
                await Task.Run(() =>
                {
                    using var decoder = SKCodec.Create(path);
                    if (decoder is null || decoder.Info.Width <= 0 || decoder.Info.Height <= 0)
                    {
                        throw new McpFailure("invalid_reference", "A decodable image is required.", new { path });
                    }
                }, call.Token);
            }
            if (bindings.Previous is not null)
            {
                var invalid = ProjectReferences.Sequences(file.Document).SelectMany(s => s.Tracks).SelectMany(t => t.Clips)
                    .Where(c => c.AssetId == asset.Id && (asset.Kind != AssetKind.Image &&
                        c.SourceTime(c.End) > info.Duration + 1e-8 || c.HasSound && !info.HasAudio))
                    .Select(c => c.Id).ToArray();
                if (invalid.Length > 0)
                {
                    throw new McpFailure("invalid_reference", "This source cannot cover the existing clips.",
                        new { assetId = asset.Id, clipIds = invalid });
                }
            }
            call.Check();
        }
        Guid? editId = null;
        if (!dryRun && bindings.HasChanges)
        {
            if (save && !Flag(args, "confirmSave"))
            {
                throw new McpFailure("confirmation_required", "Review dryRun and set confirmSave to collect and save.",
                    new { saveScope = "project", manifest = file.Path });
            }
            call.Report(.5, "staging");
            editId = await call.Studio.PublishMediaAsync(bindings, save, "HistoryMcp", () => call.EnterCommit(), call.Token);
        }
        var createdFiles = media.Where(asset => bindings.Copies.ContainsKey(asset.Id))
            .SelectMany(asset => new[] { asset.Path, asset.Path + ".meta" }).ToArray();
        return new
        {
            dryRun, editId, scope = new { kind = "project" }, saved = save && editId.HasValue,
            saveScope = save ? "project" : "media", manifest = file.Path,
            assets = media.Select(a => new { assetId = a.Id, a.Path, a.Linked, a.Kind, reused = bindings.Reused.Contains(a.Id) }),
            createdFiles
        };
    }

    private static string[] ImportPaths(JsonElement args)
    {
        if (args.TryGetProperty("paths", out var list))
        {
            if (args.TryGetProperty("path", out _) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0)
            {
                throw Invalid("paths");
            }
            return list.EnumerateArray().Select(item =>
            {
                var one = JsonSerializer.SerializeToElement(new { path = item });
                return LocalPath(one, "path");
            }).Distinct(StringComparer.Ordinal).ToArray();
        }
        return [LocalPath(args, "path")];
    }
}
