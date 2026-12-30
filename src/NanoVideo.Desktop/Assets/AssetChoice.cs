namespace NanoVideo.Desktop.Assets;

internal sealed record AssetChoice(int Index, Guid? Id, string Name, string Path, string Icon,
    bool Available = true, string? Status = null, Func<int, CancellationToken, Task<byte[]>>? Preview = null)
{
    public string Detail => string.IsNullOrEmpty(Status) ? Path : string.IsNullOrEmpty(Path) ? Status : $"{Status} · {Path}";
    public string ShortDetail { get; init; } = "";
    public bool IsCurrent { get; init; }
    public bool IsGraph => Icon == "Graph";
    public bool HasDetail => !string.IsNullOrWhiteSpace(Detail);
}
