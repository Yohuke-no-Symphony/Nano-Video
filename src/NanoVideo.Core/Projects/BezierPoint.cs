namespace NanoVideo.Core.Projects;

/// <summary>Path node coordinates with incoming and outgoing control handles relative to the node.</summary>
public readonly record struct BezierPoint(double X, double Y, double InX = 0, double InY = 0, double OutX = 0, double OutY = 0);
