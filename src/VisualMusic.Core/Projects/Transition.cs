namespace VisualMusic.Core.Projects;

public sealed record Transition(Guid Id, Guid LeftId, Guid RightId, double Duration, EffectInstance Effect);
