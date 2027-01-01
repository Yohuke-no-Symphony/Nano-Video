namespace NanoVideo.Desktop.Extensions;

/// <summary>Supplies an Avalonia control for a whole settings page or one named input on the page.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class SettingsEditorAttribute(Type settingsType, string? field = null) : Attribute
{
    public Type SettingsType { get; } = settingsType;
    public string? Field { get; } = field;
}
