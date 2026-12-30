namespace NanoVideo.Core.Frames;

/// <summary>An ARGB color stop interpolated from zero to one along each half-axis from the center of a drawing command.</summary>
public sealed record RadialGradient(uint[] Colors, float[] Stops);
