using Avalonia.Input;

namespace VisualMusic.Desktop.Workbench;

internal static class ShortcutMap
{
    public static Dictionary<string, KeyGesture?> Resolve(IEnumerable<WorkbenchCommand> commands,
        IReadOnlyDictionary<string, string>? overrides)
    {
        var result = new Dictionary<string, KeyGesture?>();
        HashSet<KeyGesture> taken = [];
        foreach (var command in commands.OrderByDescending(c => overrides?.ContainsKey(c.Id) == true))
        {
            var gesture = command.Default;
            if (overrides?.TryGetValue(command.Id, out var custom) == true)
            {
                if (string.IsNullOrWhiteSpace(custom))
                {
                    result[command.Id] = null;
                    continue;
                }
                try
                {
                    gesture = KeyGesture.Parse(custom);
                }
                catch (Exception ex) when (ex is FormatException or ArgumentException or NotSupportedException)
                {
                    gesture = command.Default;
                }
            }
            result[command.Id] = gesture is not null && taken.Add(gesture) ? gesture : null;
        }
        return result;
    }

    public static bool IsModifier(Key key) => key is Key.None or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift
        or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.System or Key.ImeProcessed
        or Key.DeadCharProcessed;

    public static string Display(KeyGesture? gesture) => gesture?.ToString()
        .Replace("Meta+", OperatingSystem.IsMacOS() ? "⌘ " : "Win+").Replace("Control+", "Ctrl+") ?? "";
}
