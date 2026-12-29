using System.Security.Cryptography;
using System.Text.Json;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Startup;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Tasks;
using NanoVideo.Mcp.Protocol;
using NanoVideo.Media;
using static NanoVideo.Desktop.Automation.McpInputs;

namespace NanoVideo.Desktop.Automation;

internal sealed partial class McpDesktopAutomation
{
    private readonly Dictionary<(string Client, string Path, Guid? Window), string> missingReviews = [];

    partial void RegisterProjects()
    {
        Register("project_open", McpAccess.Lifecycle,
            "Open an absolute .nvproj or .nvtimeline path. Use instanceId + mode=new or mode=current + windowId. " +
            "Replacing a project also requires its projectId and expectedRevision. Review missing_media before opting in.",
            Schema("""
            {
              "path":{"type":"string"},
              "mode":{"enum":["current","new"]},
              "unsavedChanges":{"enum":["cancel","save","discard"],"default":"cancel"},
              "openWithoutMedia":{"type":"boolean","default":false}
            }
            """, "instanceId", "mode", "path"), ProjectCommandAsync);
        Register("project_create", McpAccess.Lifecycle,
            "Create a project in a new subdirectory. Use instanceId + mode=new or mode=current + windowId. " +
            "Replacing a project requires its projectId and expectedRevision. Optional template is a library name or registered path.",
            Schema("""
            {
              "parentDirectory":{"type":"string"},
              "name":{"type":"string"},
              "mode":{"enum":["current","new"]},
              "unsavedChanges":{"enum":["cancel","save","discard"],"default":"cancel"},
              "template":{"type":"string"},
              "masterAudio":{"type":"string"},
              "linkAudio":{"type":"boolean","default":false}
            }
            """, "instanceId", "mode", "parentDirectory", "name"), ProjectCommandAsync);
        Register("project_activate", McpAccess.Lifecycle, "Focus the selected project without changing its content.",
            Schema("{}"), ProjectCommandAsync);
        Register("timeline_activate", McpAccess.Lifecycle, "Explicitly switch to a timeline in the selected project.",
            Schema("""{"timelineId":{"type":"string"}}""", "timelineId"), ProjectCommandAsync);
        Register("project_save", McpAccess.Lifecycle, "Save the current committed revision. Resolve external conflicts in the desktop.",
            Schema("{}"), ProjectCommandAsync);
        Register("project_save_as", McpAccess.Lifecycle, "Save a new copy, then continue in the same window with a new session ID.",
            Schema("""{"parentDirectory":{"type":"string"},"name":{"type":"string"}}""", "parentDirectory", "name"),
            ProjectCommandAsync);
        Register("project_close", McpAccess.Lifecycle, "Close one project. Unsaved changes cancel unless explicitly saved or discarded.",
            Schema("""{"unsavedChanges":{"enum":["cancel","save","discard"],"default":"cancel"}}"""), ProjectCommandAsync);
    }

    private async Task<object> ProjectCommandAsync(McpCall call)
    {
        try
        {
            switch (call.Name)
            {
                case "project_open":
                case "project_create":
                    return await OpenProjectAsync(call);
                case "project_activate":
                    call.EnterCommit();
                    StudioHost.Activate(call.Studio.Window);
                    return ProjectState(call.Studio);
                case "timeline_activate":
                    var id = Id(call.Args, "timelineId");
                    if (!call.Studio.Document.Timelines.Any(t => t.Id == id))
                    {
                        throw new McpFailure("invalid_reference", "Timeline is not part of the selected project.", new { timelineId = id });
                    }
                    call.EnterCommit();
                    if (!await call.Studio.SwitchTimelineAsync(id, interactive: false))
                    {
                        throw new McpFailure("pending_draft", "The timeline switch was cancelled.", ProjectState(call.Studio));
                    }
                    return ProjectState(call.Studio);
                case "project_save":
                    await call.Studio.SaveProjectAsync(call.EnterSaveCommit, call.Token);
                    return new
                    {
                        call.Studio.File!.Path, savedRevision = call.Studio.Revision, hasUnsavedChanges = call.Studio.Modified
                    };
                case "project_save_as":
                    var copy = await CreateProjectFileAsync(call, copy: true, call.Check);
                    return OpenedProject(await call.Studio.AttachCopyAsync(copy, interactive: false));
                case "project_close":
                    var policy = ClosePolicy(call.Args);
                    CheckUnsaved(call.Studio, policy);
                    if (policy == UnsavedPolicy.Save && call.Studio.HasPendingRefresh)
                    {
                        throw new McpFailure("external_changes", "Resolve pending external changes in NanoVideo.");
                    }
                    call.EnterCommit();
                    if (!await call.Studio.RequestCloseAsync(policy))
                    {
                        throw new McpFailure("project_busy", "The project could not be closed.", ProjectState(call.Studio));
                    }
                    return new
                    {
                        closed = true, remainingProjects = host.Sessions.Select(s => s.ProjectId).ToArray(),
                        welcome = startup.Welcome?.IsVisible == true, welcomeWindowId = (startup.Welcome?.DataContext as WelcomeViewModel)?.WindowId
                    };
                default:
                    throw new McpFailure("unknown_tool", "Unknown project command.");
            }
        }
        catch (ProjectRecoveryException error)
        {
            throw Recovery(error);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or
                                      InvalidDataException or NotSupportedException)
        {
            if (call.Target is { } target && (target.HasPendingRefresh ||
                target.File is { } file && TimelineFiles.HasExternalChanges(file)))
            {
                throw new McpFailure("external_changes", error.Message, ProjectState(target));
            }
            throw new McpFailure("operation_failed", error.Message);
        }
    }

    private async Task<object> OpenProjectAsync(McpCall call)
    {
        var args = call.Args;
        _ = Id(args, "instanceId");
        var newWindow = Text(args, "mode") switch
        {
            "new" => true,
            "current" => false,
            _ => throw Invalid("mode")
        };
        var windowId = OptionalId(args, "windowId");
        if (newWindow && (windowId.HasValue || call.Target is not null) || !newWindow && !windowId.HasValue)
        {
            throw Invalid("windowId");
        }
        var policy = ClosePolicy(args);
        void CheckTarget()
        {
            call.Check();
            if (!newWindow && call.Target is null)
            {
                if (startup.Welcome is not { IsVisible: true, DataContext: WelcomeViewModel welcome } || welcome.WindowId != windowId)
                {
                    throw new McpFailure("project_not_open", "Choose the current welcome window or specify the open projectId.");
                }
                if (welcome.Busy || startup.Welcome.OwnedWindows.Count > 0)
                {
                    throw new McpFailure("project_busy", "The welcome window is busy.");
                }
            }
        }

        CheckTarget();
        string path;
        if (call.Name == "project_create")
        {
            CheckUnsaved(call.Target, policy);
            path = (await CreateProjectFileAsync(call, copy: false, CheckTarget)).Path;
        }
        else
        {
            path = LocalPath(args, "path");
            if (!path.EndsWith(".nvproj", StringComparison.OrdinalIgnoreCase) &&
                !path.EndsWith(".nvtimeline", StringComparison.OrdinalIgnoreCase))
            {
                throw Invalid("path");
            }
        }
        var key = (call.ClientId, StudioTaskScope.FileResource(path), windowId);
        var allowMissing = Flag(args, "openWithoutMedia");
        ProjectOpenPlan? inspected = null;
        bool Review(ProjectOpenPlan plan)
        {
            inspected = plan;
            var snapshot = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                plan.File.ManifestRevision, plan.Missing,
                timelines = plan.File.Document.TimelineFiles.Select(item => new { item.Id, item.Revision }),
                graphs = plan.File.Document.GraphFiles.Select(item => new { item.Id, item.Revision })
            })));
            var approved = allowMissing && missingReviews.GetValueOrDefault(key) == snapshot;
            missingReviews[key] = snapshot;
            return approved;
        }

        var result = await host.OpenAsync(call.Target, path, newWindow,
            new(Unsaved: policy, Token: call.Token, Check: CheckTarget, EnterCommit: () => call.EnterCommit(), ReviewMissing: Review));
        if (result.Status == ProjectOpenStatus.MissingMedia && inspected is not null)
        {
            throw new McpFailure("missing_media", "Review the affected media. Use a new requestId with openWithoutMedia=true to proceed.",
                new
                {
                    result.Path,
                    missing = inspected.Missing.Select(asset => new
                    {
                        assetId = asset.Id, asset.Name, asset.Kind, path = AssetCatalog.Resolve(inspected.File, asset), asset.Linked,
                        timelineIds = inspected.File.Document.Timelines.Where(t => t.MasterId == asset.Id ||
                            t.Sequence.Tracks.Any(track => track.Clips.Any(clip => clip.AssetId == asset.Id))).Select(t => t.Id)
                    })
                });
        }
        if (result.Status == ProjectOpenStatus.Cancelled)
        {
            call.Check();
            CheckUnsaved(call.Target, policy);
            throw new McpFailure(result.Studio?.HasDraft == true ? "pending_draft" : "project_busy",
                "Opening the selected project was cancelled. Refresh the window list.");
        }
        if (result.Failure is { } failure)
        {
            throw failure;
        }
        if (!result.Success)
        {
            throw new McpFailure("open_failed", result.Error ?? "The project could not be opened.", new { path, result.Detail });
        }
        missingReviews.Remove(key);
        return OpenedProject(result);
    }

    private async Task<ProjectFile> CreateProjectFileAsync(McpCall call, bool copy, Action check)
    {
        var parent = LocalPath(call.Args, "parentDirectory");
        var name = Text(call.Args, "name");
        var path = ProjectCreationService.Target(parent, name);
        var destination = Path.GetDirectoryName(path)!;
        if (Path.Exists(destination))
        {
            throw new McpFailure("output_exists", "Choose an unused project directory.", new { path = destination });
        }
        var template = copy ? null : OptionalText(call.Args, "template");
        var master = !copy && call.Args.TryGetProperty("masterAudio", out _) ? LocalPath(call.Args, "masterAudio") : null;
        var link = !copy && Flag(call.Args, "linkAudio");
        var scope = call.Target?.Operations ?? new StudioTaskScope(host.Tasks, () => name);
        var source = copy ? call.Studio.File : null;
        return await scope.RunAsync(copy ? "Tasks.SaveProjectCopy" : "Tasks.CreateProject", async context =>
        {
            if (template is not null)
            {
                source = await Task.Run(() =>
                {
                    var catalog = new LibraryCatalog(host.DirectoryPath);
                    var matches = catalog.ListTemplates().Where(row => row.Path == template || row.Name == template).ToArray();
                    if (matches.Length != 1)
                    {
                        throw new McpFailure(matches.Length == 0 ? "invalid_reference" : "target_ambiguous",
                            "Specify a unique template name or its library path.");
                    }
                    return catalog.OpenTemplate(matches[0]);
                }, context.CancellationToken);
            }
            if (master is not null && (!File.Exists(master) || AssetCatalog.CandidateKind(master) != AssetKind.Audio))
            {
                throw Invalid("masterAudio");
            }
            var info = master is null ? null : await MediaProbe.ReadAsync(master, context.CancellationToken);
            if (info is { HasAudio: false })
            {
                throw Invalid("masterAudio");
            }
            var document = source is null ? ProjectDocument.CreateDefault(name) : source.Document with { Name = name };
            if (copy && source is not null && await Task.Run(() => TimelineFiles.HasExternalChanges(source), context.CancellationToken))
            {
                throw new McpFailure("external_changes", "Review externally changed files before saving a copy.");
            }
            check();
            context.EnterCommit();
            call.EnterCommit();
            return await Task.Run(() => ProjectCreationService.Create(parent, document, source, master, link, info?.DurationSeconds));
        }, canCancel: true, resource: path, cancellationToken: call.Token);
    }

    private static UnsavedPolicy ClosePolicy(JsonElement args) => OptionalText(args, "unsavedChanges") switch
    {
        "save" => UnsavedPolicy.Save,
        "discard" => UnsavedPolicy.Discard,
        "cancel" or null => UnsavedPolicy.Cancel,
        _ => throw Invalid("unsavedChanges")
    };

    private static void CheckUnsaved(StudioController? target, UnsavedPolicy policy)
    {
        if (target is { Modified: true } && policy == UnsavedPolicy.Cancel)
        {
            throw new McpFailure("unsaved_changes", "Choose unsavedChanges=save or discard to continue.", ProjectState(target));
        }
    }

    private static object ProjectState(StudioController studio) => new
    {
        studio.WindowId, studio.ProjectId, studio.Revision, studio.File!.Path, studio.Document.Name,
        studio.Document.TimelineId, hasUnsavedChanges = studio.Modified, studio.HasDraft, studio.HasPendingRefresh
    };

    private static object OpenedProject(ProjectOpenResult result)
    {
        var studio = result.Studio!;
        return new
        {
            studio.WindowId, studio.ProjectId, studio.Revision, result.Path, studio.Document.Name,
            studio.Document.TimelineId, activated = result.Status == ProjectOpenStatus.Activated,
            hasUnsavedChanges = studio.Modified, warning = result.Error
        };
    }
}
