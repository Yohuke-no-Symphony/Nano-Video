# 2D drawing and scenes

English · [简体中文](drawing.zh-CN.md)

The project canvas starts at the top left. A C# drawing node returns canvas instructions in a `DrawCommand[]`. Try replacing the default drawing node's `Evaluate` method with this example.

```csharp
public void Evaluate(FrameContext frame)
{
    var x = 900f + 300f * MathF.Sin((float)frame.TimeSeconds);
    var radius = 12f + 140f * (float)Energy;
    Layer =
    [
        new(x - radius, 540 - radius, radius * 2, radius * 2, 0xFF73D8C1)
        {
            Shape = ShapeKind.Ellipse
        },
        new(80, 90, 400, 42, 0xFFFFFFFF)
        {
            Shape = ShapeKind.Text,
            Content = $"第 {frame.FrameIndex} 帧"
        }
    ];
}
```

For `ShapeKind.Path`, set `Content` to SVG path data. For `Image`, use the asset ID of an imported image. A `Line` uses width and height as the displacement from start to end. Set `StrokeWidth` for the outline, `Rotation` in degrees and `Radius` for rounded rectangle corners.

In a graph, connect the layer to the layer input of an alpha mask and a shape such as an ellipse to the mask input. Particles depend on the node ID, project time and energy. Scrubbing back to a given time restores the same state.

Manage chapters, artwork and anchors under **Picture → Scenes and camera**. An Image input node with no assigned image follows the active scene. The layer is center-cropped to the canvas aspect ratio before camera zoom and pan. The anchor undergoes the same transform. Scene start times use project time. Transition duration in seconds controls the background fade-in. Scripts can read the variant number. Use `Gradient` for radial color stops and `Additive` for a glow overlay. See the [spectrum halo example](script-projects.md).
