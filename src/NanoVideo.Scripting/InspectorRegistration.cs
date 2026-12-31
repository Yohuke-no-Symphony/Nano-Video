namespace NanoVideo.Scripting;

/// <summary>Editor registrations for the compiled version. Stores declarations without retaining project runtime types.</summary>
public sealed record InspectorRegistration(Guid SourceId, string Editor, string Target,
    bool Drawer, string? Field, bool Inherit, bool Attribute)
{
    public string? View { get; init; }
    public bool Executable { get; init; }
    public bool Preview { get; init; }
}
