# 二维绘图与 SkSL 验收

预览和导出共用 `FramePipeline.EvaluateAsync`。横条起止点、时值和命中时刻由 C# 按当前帧求值。`GeometryPass.Draw` 按[绘图命令](drawing.md)顺序绘制矩形、线段、椭圆、SVG 路径、文字和图片，命令颜色使用非预乘 ARGB。图层可继续做变换、透明度遮罩和合成，具体连线见[无代码指南](visual-programming.md)。

「动态背景」是内置绘制节点，支持颜色、运动和音频输入。[六套音频模板](../Templates/README.md)展示了它与频谱、波形和粒子的组合。自定义光效可从「素材库 → 脚本 → 新建脚本 → SkSL 光效」添加。`RuntimeEffectPass` 复用已编译的效果，在管线释放时销毁。

## SkSL 参数

着色器只需声明实际使用的参数。入口使用 `half4 main(float2 p)`，返回预乘颜色。`Draw` 在画布的本地坐标内覆盖指定尺寸的矩形，沿用已有变换、裁剪及默认的源叠加混合。

| 声明 | 输入 |
| --- | --- |
| `uniform float time;` | 当前帧起点，单位为秒 |
| `uniform float2 resolution;` | 逻辑画布的宽和高 |
| `uniform float energy;` | 节点能量输入乘以增益 |
| `uniform float motion;` | 节点的运动参数 |
| `uniform float4 tint;` | 节点颜色 |
| `uniform float bandCount;` | 数据输入中的样本数，未接数据时为 0 |
| `uniform shader spectrum;` | 单行灰度纹理。第 i 个样本用 `spectrum.eval(float2(i + 0.5, 0.5)).r` 读取。数值限制在 0 至 1 后量化到 8 位，空数据返回黑色 |
| `uniform shader inputLayer;` | 可用 `inputLayer.eval(p)` 采样的图层。未传时为透明黑 |
| `uniform shader score;` | 仅用于直接调用绘制 API 的实验。声明后须显式传入数据纹理，桌面节点没有此输入 |

构造函数会报告 SkSL 编译错误和未绑定的参数名。只有声明 `inputLayer` 才会创建输入图层的离屏表面。工程中的时间、轨道与命中运算保留在几何路径，避免因不同后端对数据纹理的取值范围处理不同而漏画事件。

## 复测

在仓库根目录运行常规 CPU 测试。两项 Metal 测试默认标为跳过。

```sh
dotnet test Tests/VisualMusic.Rendering.Tests -c Release
```

在可用 Metal 的 Mac 上运行以下命令。测试直接创建系统默认 GPU 的命令队列和 Skia Metal 上下文，检查真实渲染后端并从离屏表面读回像素。启用后无法创建 GPU 上下文会导致测试失败。

```sh
VISUAL_MUSIC_TEST_METAL=1 dotnet test Tests/VisualMusic.Rendering.Tests -c Release --logger 'console;verbosity=detailed'
```

## 实测结果

使用 SkiaSharp 3.119.4 在 Apple M5 Max 上运行上述离屏测试。

| 数据读取或画面 | CPU | Metal |
| --- | --- | --- |
| `RgbaF32` 原始值 | 全部保留 | 超出正常颜色范围的值未能保留 |
| `Rgba8888` 定点对照 | 全部保留 | 全部保留 |
| 横条与光效 | 位置、颜色及辉光通过 | 位置、颜色及辉光通过 |

数据探针读取 2 × 2 个相邻记录，覆盖换行、负值、带小数的大坐标和非 1 的第四通道。目标画布带 sRGB 色彩空间。原始浮点路径的 GPU 结果作为能力记录，定点对照和几何定位均必须通过。定点对照将每个样本乘 256 后存为小端有符号整数，一枚纹素承载一个样本，仅用于验证这组输入。

`ScoreProbe.Draw` 使用 1920 × 1080 逻辑画布，测试时为 60 fps。在第 2388、2400、2412 帧读取第 808 行，横条左缘分别为 1020、960、900 像素，宽度保持 300 像素。第 2400 帧触线变色。回拖到 2399 帧再前进一帧，左缘从 965 回到 960。测试还对比无光效的几何基准与合成结果，确认光晕在横条外可见。

这些结果覆盖离屏渲染。窗口缩放、实际播放帧率、Windows GPU 和编码后的画面需要单独验收。
