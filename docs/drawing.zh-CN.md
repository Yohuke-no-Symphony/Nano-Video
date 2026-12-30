# 二维绘图与场景

[English](drawing.md) · 简体中文

工程画布以左上角为原点。C# 绘制节点通过 `DrawCommand[]` 返回画布指令。以下代码可替换默认绘制节点的 `Evaluate` 方法。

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

`ShapeKind.Path` 的 `Content` 接收 SVG 路径数据，`Image` 接收已导入图片的素材 ID，`Line` 以宽高表示端点相对起点的位移。描边宽度由 `StrokeWidth` 控制，`Rotation` 使用角度，`Radius` 控制矩形圆角。

在节点图中把图层接入「透明度遮罩」的图层输入，再将椭圆等形状接入遮罩输入。粒子根据节点 ID、工程时间和能量计算，反向拖动可回到同一状态。

通过「画面 → 场景与镜头」维护章节、曲绘与锚点。未指定具体图片的「画面输入」节点跟随当前场景。图层先按画布比例居中裁剪，再应用镜头缩放和平移，锚点使用同一变换。场景起点按工程时间设置，转场秒数控制背景淡入。「变体编号」可由脚本读取。用 `Gradient` 设置径向色标，启用 `Additive` 可以叠加辉光。参见[频谱光晕示例](script-projects.zh-CN.md)。
