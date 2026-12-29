using NanoVideo.Application.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Automation;

internal sealed partial class McpDesktopAutomation
{
    partial void RegisterEditing()
    {
        Register("apply_edits", McpAccess.Write,
            "Preflight or atomically commit ordered edits to one timeline or the project. Use a new requestId to commit after dryRun. " +
            "Refer to a tempId in later ID fields. Time objects use frame (zero-based), seconds, localSeconds or sourceSeconds.",
            McpEditSchema.Apply(), call => new McpEditBatch(call).RunAsync());
        Register("get_history", McpAccess.Read,
            "Inspect undo and redo heads of a timeline or project, independent of the focused panel.",
            McpEditSchema.History(false), HistoryAsync);
        Register("undo", McpAccess.Write, "Undo exactly the expected edit in one scope.",
            McpEditSchema.History(true), HistoryAsync);
        Register("redo", McpAccess.Write, "Redo exactly the expected edit in one scope.",
            McpEditSchema.History(true), HistoryAsync);
        RegisterPropertyTools();
        RegisterMediaTools();
        RegisterOutputTools();
    }

    partial void RegisterPropertyTools();
    partial void RegisterMediaTools();
    partial void RegisterOutputTools();

    private static async Task<object> HistoryAsync(McpCall call)
    {
        var timelineId = McpEditArguments.Scope(call.Args);
        var edits = call.Studio.Edits;
        if (timelineId.HasValue && !call.Studio.Document.Timelines.Any(line => line.Id == timelineId))
        {
            throw new McpFailure("invalid_reference", "The timeline is not in the selected project.", new { timelineId });
        }
        if (call.Name != "get_history")
        {
            var undo = call.Name == "undo";
            var expected = McpInputs.Id(call.Args, "expectedEditId");
            if (edits.Peek(timelineId, undo)?.Id != expected)
            {
                throw Conflict(undo);
            }
            call.EnterCommit();
            try
            {
                if (timelineId is { } id)
                {
                    edits.RestoreTimeline(id, undo, expected);
                }
                else
                {
                    await edits.RestoreProjectAsync(undo, expected);
                }
            }
            catch (Exception error) when (error is InvalidOperationException or InvalidDataException or
                                                IOException and not ProjectRecoveryException)
            {
                throw Conflict(undo, error.Message);
            }
        }
        return new
        {
            scope = call.Args.GetProperty("scope"),
            undo = Describe(edits.Peek(timelineId, true)),
            redo = Describe(edits.Peek(timelineId, false))
        };

        McpFailure Conflict(bool undo, string? reason = null) =>
            new("history_conflict", reason ?? "Read the current history head before retrying.",
                new { current = Describe(edits.Peek(timelineId, undo)) });

        static object? Describe(EditCheckpoint? head) => head is null ? null : new
        {
            editId = head.Id, action = head.Action is null ? null : UiLanguage.Get(head.Action),
            source = head.Action switch { "HistoryMcp" => "mcp", "HistoryBatch" => "editorTool", _ => "desktop" }
        };
    }
}
