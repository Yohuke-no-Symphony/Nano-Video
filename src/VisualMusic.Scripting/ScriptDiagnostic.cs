namespace VisualMusic.Scripting;

public sealed record ScriptDiagnostic(string Id, string Message, int Line, int Column, bool IsError)
{
    public Guid? ScriptId { get; init; }
    public string? FilePath { get; init; }
    public int Length { get; init; } = 1;
}
