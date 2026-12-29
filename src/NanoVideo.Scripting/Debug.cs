using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace NanoVideo.Scripting;

public static class Debug
{
    internal static AsyncLocal<ScriptLogSession?> Current { get; } = new();

    public static void Log(object? message) => Write("Log", message);
    public static void LogWarning(object? message) => Write("Warning", message);
    public static void LogError(object? message) => Write("Error", message);
    public static void Warning(object? message) => LogWarning(message);
    public static void Error(object? message) => LogError(message);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Write(string level, object? message) =>
        Current.Value?.Write(level, message?.ToString() ?? "null", new StackTrace(true));
}
