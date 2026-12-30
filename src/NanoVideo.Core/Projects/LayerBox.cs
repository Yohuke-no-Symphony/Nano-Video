namespace NanoVideo.Core.Projects;

/// <summary>Layer layout bounds in project pixels, with the origin at the canvas center.</summary>
public sealed record LayerBox(double Width, double Height, ImageFit Fit = ImageFit.Contain);
