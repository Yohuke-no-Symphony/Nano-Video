namespace VisualMusic.Scripting;

public sealed record ScriptDiagnostic(string Id, string Message, int Line, int Column, bool IsError);
