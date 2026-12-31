namespace NanoVideo.Core.Projects;

/// <summary>At is measured in controller seconds. An empty From GUID matches any active state.</summary>
public sealed record RigTransition(Guid From, Guid To, double At, double Fade = 0);
