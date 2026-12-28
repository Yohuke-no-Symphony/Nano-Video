using Avalonia.Input;

namespace NanoVideo.Desktop.Workbench;

internal static class ShortcutMap
{
    public static KeyModifiers PrimaryModifier => OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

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

    /// <summary>按平台显示修饰键与主键，保留原始快捷键用于存储和匹配。</summary>
    public static IReadOnlyList<string> Keycaps(KeyGesture? gesture)
    {
        if (gesture is null)
        {
            return [];
        }
        var mac = OperatingSystem.IsMacOS();
        var keys = new List<string>(5);
        var modifiers = gesture.KeyModifiers;
        if (modifiers.HasFlag(KeyModifiers.Control))
        {
            keys.Add(mac ? "⌃control" : "Ctrl");
        }
        if (modifiers.HasFlag(KeyModifiers.Alt))
        {
            keys.Add(mac ? "⌥option" : "Alt");
        }
        if (modifiers.HasFlag(KeyModifiers.Shift))
        {
            keys.Add(mac ? "⇧shift" : "⇧Shift");
        }
        if (modifiers.HasFlag(KeyModifiers.Meta))
        {
            keys.Add(mac ? "⌘cmd" : "⊞Win");
        }
        keys.Add(gesture.Key switch
        {
            Key.Left => "←",
            Key.Right => "→",
            Key.Up => "↑",
            Key.Down => "↓",
            Key.Enter => mac ? "⏎Return" : "↵Enter",
            Key.Escape => mac ? "⎋Esc" : "Esc",
            Key.Back => "⌫Backspace",
            Key.Delete when mac => "⌦Delete",
            Key.Tab => "⇥Tab",
            Key.OemPlus => "+",
            Key.OemMinus => "-",
            Key.OemComma => ",",
            Key.OemPeriod => ".",
            Key.OemQuestion => "/",
            Key.OemSemicolon => ";",
            Key.OemQuotes => "'",
            Key.OemOpenBrackets => "[",
            Key.OemCloseBrackets => "]",
            Key.OemPipe => "\\",
            Key.OemTilde => "`",
            >= Key.D0 and <= Key.D9 => (gesture.Key - Key.D0).ToString(),
            _ => gesture.Key.ToString()
        });
        return keys;
    }
}
