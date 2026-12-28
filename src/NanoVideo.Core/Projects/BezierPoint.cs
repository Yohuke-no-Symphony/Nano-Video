namespace NanoVideo.Core.Projects;

/// <summary>路径节点坐标和相对该节点的入、出控制柄。</summary>
public readonly record struct BezierPoint(double X, double Y, double InX = 0, double InY = 0, double OutX = 0, double OutY = 0);
