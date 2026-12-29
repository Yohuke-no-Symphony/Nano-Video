using System.Globalization;
using System.Text.Json;
using NanoVideo.Application.Tasks;
using NanoVideo.Desktop.Studio;
using NanoVideo.Mcp.Protocol;

namespace NanoVideo.Desktop.Automation;

internal sealed class McpCall
{
    private readonly McpToolCall request;
    private readonly Action<bool, long?> check;
    private readonly StudioTaskContext? task;
    private readonly CancellationToken token;
    private bool committed;

    internal McpCall(McpToolCall request, StudioController? target, Action<bool, long?> check, CancellationToken token,
        StudioTaskContext? task = null)
    {
        this.request = request;
        this.check = check;
        this.token = token;
        this.task = task;
        Target = target;
        RequestId = McpInputs.OptionalText(request.Arguments, "requestId") ?? "";
    }

    public string Name => request.Name;
    public string ClientId => request.ClientId;
    public string RequestId { get; }
    public JsonElement Args => request.Arguments;
    public CancellationToken Token => committed ? CancellationToken.None : token;
    public StudioController? Target { get; }
    public StudioController Studio => Target ?? throw new McpFailure("project_required", "Select an open project.");

    public void Check()
    {
        Token.ThrowIfCancellationRequested();
        check(false, null);
    }

    public void CheckFrozen()
    {
        Token.ThrowIfCancellationRequested();
        check(true, null);
    }

    internal StudioTaskContext TaskContext => task ?? throw new InvalidOperationException();

    public void EnterCommit(bool frozen = false) => EnterCommit(frozen, null);

    public void EnterSaveCommit(long baseRevision) => EnterCommit(false, baseRevision);

    private void EnterCommit(bool frozen, long? saveBaseRevision)
    {
        if (committed)
        {
            return;
        }
        token.ThrowIfCancellationRequested();
        check(frozen, saveBaseRevision);
        task?.EnterCommit();
        committed = true;
    }

    public void Report(double fraction, string stage) =>
        task?.ReportProgress(new("Tasks.Mcp", Math.Clamp(fraction, 0, 1), 1, stage));

    public object Page<T>(IEnumerable<T> source, string key = "items")
    {
        var limit = 100;
        if (Args.TryGetProperty("limit", out var size) &&
            (size.ValueKind != JsonValueKind.Number || !size.TryGetInt32(out limit) || limit is < 1 or > 500))
        {
            throw McpInputs.Invalid("limit");
        }
        var filter = Args.EnumerateObject().Where(pair => pair.Name is not ("cursor" or "limit"))
            .ToDictionary(pair => pair.Name, pair => pair.Value);
        var identity = McpRequestIdentity.Digest(request with
        {
            Arguments = JsonSerializer.SerializeToElement(new { filter, key, Studio.ProjectId, Studio.Revision })
        });
        var offset = 0;
        if (McpInputs.OptionalText(Args, "cursor") is { } cursor)
        {
            if (cursor.Split('.') is not [var hash, var page] || hash != identity ||
                !int.TryParse(page, NumberStyles.None, CultureInfo.InvariantCulture, out offset) || offset <= 0)
            {
                throw new McpFailure("stale_cursor", "The cursor belongs to another query or project revision.");
            }
        }
        var items = source.Skip(offset).Take(limit + 1).ToArray();
        if (items.Length == 0 && offset != 0)
        {
            throw new McpFailure("stale_cursor", "Start a new query.");
        }
        return new Dictionary<string, object?>
        {
            [key] = items.Take(limit).ToArray(),
            ["nextCursor"] = items.Length > limit ? $"{identity}.{checked(offset + limit)}" : null
        };
    }
}
