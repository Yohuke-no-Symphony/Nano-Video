using NanoVideo.Localization;

namespace NanoVideo.Scripting;

public sealed record ScriptDiagnostic(string Id, string Message, int Line, int Column, bool IsError)
{
    // Cached analyses survive language changes. Keep literal compiler and user messages untouched.
    [System.Text.Json.Serialization.JsonInclude]
    internal string? MessageId { get; init; }
    public string Message
    {
        get => MessageId is { } key ? LanguageCatalog.Get(key) : field;
        init;
    } = Message;

    internal static ScriptDiagnostic Localized(string id, string messageId, int line, int column, bool isError) =>
        new(id, "", line, column, isError) { MessageId = messageId };

    public Guid? ScriptId { get; init; }
    public Guid? ComponentId { get; init; }
    public Guid? ObjectId { get; init; }
    public string? FilePath { get; init; }
    public int Length { get; init; } = 1;
}
