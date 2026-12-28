namespace NanoVideo.Core.Projects;

/// <summary>以画布中心为原点的图层布局框，尺寸使用工程像素。</summary>
public sealed record LayerBox(double Width, double Height, ImageFit Fit = ImageFit.Contain);
