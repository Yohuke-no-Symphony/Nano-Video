using Avalonia;
using Avalonia.Controls;

namespace NanoVideo.Desktop.Workbench;

internal readonly record struct UiLabel(string Value, object[]? Arguments)
{
    private readonly Func<string>? resolve;

    public UiLabel(Func<string> resolve) : this("", null)
    {
        this.resolve = resolve;
    }

    // User text is always literal. Only UiLanguage.Resource supplies a resource ID and arguments.
    public static implicit operator UiLabel(string text) => new(text, null);

    public override string ToString() => Arguments switch
    {
        null => resolve?.Invoke() ?? Value,
        [] => UiLanguage.Get(Value),
        _ => UiLanguage.Format(Value, Arguments)
    };

    public void Bind(Control target, AvaloniaProperty property)
    {
        if (resolve is not null)
        {
            UiLanguage.Bind(target, property, resolve);
        }
        else if (Arguments is not null)
        {
            UiLanguage.Bind(target, property, Value, Arguments);
        }
        else
        {
            target.SetValue(property, Value);
        }
    }
}
