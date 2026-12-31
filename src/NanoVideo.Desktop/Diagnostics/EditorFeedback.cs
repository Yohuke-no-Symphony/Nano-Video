namespace NanoVideo.Desktop.Diagnostics;

internal sealed class EditorFeedback(Action<string, string>? log)
{
    private (string Level, string? Message) issue;

    public string Status { get; private set; } = "";

    public void Report(string level, string message)
    {
        Status = message;
        log?.Invoke(level, message);
    }

    // Continuous edits can evaluate the same invalid draft on every pointer move.
    // Only report a new issue or a recurrence after recovery. Explicit actions use Report.
    public void SetIssue(string? message, string level = "Error")
    {
        Status = message ?? "";
        if (issue == (level, message))
        {
            return;
        }
        issue = (level, message);
        if (!string.IsNullOrEmpty(message))
        {
            log?.Invoke(level, message);
        }
    }
}
