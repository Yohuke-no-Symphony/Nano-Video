namespace NanoVideo.Pipeline;

/// <summary>A specific use of an input in the current work. Instance IDs distinguish ports in shared graphs.</summary>
public sealed record MusicReplacementInput(Guid OwnerId, Guid BindingId, string Label, MusicInputRoute Route,
    Guid? ControllerId = null);
