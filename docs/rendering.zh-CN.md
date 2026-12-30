# 时间线合成、二维绘图与 HLSL

[English](rendering.md) · 简体中文

预览和导出共用 `FramePipeline` 的帧求值与[组件生命周期](components.zh-CN.md)。横条起止点、时值和命中时刻由 C# 按当前帧求值。`GeometryPass.Draw` 按[绘图命令](drawing.zh-CN.md)顺序绘制矩形、线段、椭圆、SVG 路径、文字和图片，命令颜色使用非预乘 ARGB。图层可继续做变换、透明度遮罩和合成，具体连线见[无代码指南](visual-programming.zh-CN.md)。

## 每帧的合成顺序

1. `TimelineEngine.At` 按完整时间线秒数确定活动片段、转场及章节。图片和视频由 `LayerLayout` 在局部框内适配。图片可在解码后缓存非透明像素边界，文字与形状由 `TextPass`、`ShapePass` 绘制。子合成先在透明画布上按其画布和帧率求值，再作为当前片段的内容参与布局。视频按片段源时间及原始显示时间戳选帧，顺播复用解码器，回跳或远距离跳转时重新定位。特效片段由生成图产生画面。
2. 在文字布局的字簇上求逐字动画。先处理内容材质，在片段局部空间依次应用局部效果与蒙版，再应用基础变换和整体位移，然后按时间线展开列表从下到上的顺序运行画布效果，最后应用片段不透明度和入场或出场。只有启用且处于局部有效区间的处理图参与。可以在任意两个处理图之间加一层可排序的变换特效。
3. 单边过渡在一端使用透明画面，调整层使用下方的合成结果。处于双画面转场区间时，两张处理后的画面分别送到 A 和 B。转场进度为 `(当前时间 − B 的开始时间) / 转场时长`。两段视频在重叠期间分别解码，按自己的采样时间继续播放。旁路转场时进度小于 0.5 显示 A，之后显示 B。
4. 对同轨结果应用轨道变换及处理图。同级可见轨道默认从下到上叠加，手动指定队列可改变次序。调整层处理同级下方的合成画面。详见[材质与样式](materials-and-styles.zh-CN.md)。嵌套组先递归合成子画面，再应用组基础变换和处理图。组不透明度只作用于合成后的整体一次。例如两个完全重叠的不透明图层放入 50% 不透明度的组，结果是最上方的图层以 50% 不透明度覆盖组外背景。
5. 最后将结果绘制到画布底色上。导出复用这一顺序。视频、粒子、HLSL 或脚本工作进程参与时逐帧求值，避免跨帧共享解码器或执行状态。

「动态背景」是内置绘制节点，支持颜色、运动和音频输入。可在生成图中与频谱、波形和粒子组合。可在工程文件面板任意素材目录创建 HLSL 着色器，参见[模板及执行后端](hlsl.zh-CN.md)。`RuntimeEffectPass` 复用已编译的效果，在管线释放时销毁。

## HLSL 参数

着色器只需声明实际使用的参数。默认像素入口使用 `float4 PSMain(float4 position : SV_Position) : SV_Target`，返回预乘颜色。`Draw` 在画布的本地坐标内覆盖指定尺寸的矩形，沿用已有变换、裁剪及默认的源叠加混合。

| 声明 | 输入 |
| --- | --- |
| `float time;` | 动画时间 `frame.TimeSeconds`，以秒为单位，遵循选段动画模式 |
| `float clipTime;` | 画面片段局部秒数 `frame.ClipSeconds` |
| `float sourceTime;` | 片段源秒数 `frame.ClipSourceSeconds`，包含源入点与速率 |
| `float chapter;` | 当前章节序号，首章为 0，没有活动章节时为 −1 |
| `float chapterTime;` | 本章已过秒数 |
| `float chapterProgress;` | 本章归一化进度 |
| `float2 anchor;` | 绑定的归一化画面焦点，默认位于中心 |
| `float progress;` | 节点的「转场进度」数值输入，在转场图中连接同名图输入 |
| `float2 resolution;` | 当前 Pass 目标的宽和高 |
| `float energy;` | 节点能量输入乘以增益 |
| `float motion;` | 节点的运动参数 |
| `float4 tint;` | 节点颜色 |
| `float bandCount;` | 数据输入中的样本数，未接数据时为 0 |
| `Texture2D<float4> spectrum;` | 单行灰度纹理。第 i 个样本用 `spectrum.Load(int3(i, 0, 0)).r` 读取。数值限制在 0 至 1 后量化到 8 位，空数据返回黑色 |
| `Texture2D<float4> inputLayer;` | 可用 `inputLayer.Load(int3(position.xy, 0))` 采样的图层。未传时为透明黑 |
| `Texture2D<float4> inputLayerB;` | 第二路图层，以 `inputLayerB.Load(int3(position.xy, 0))` 采样。未传时为透明黑 |
| `Texture2D<float4> score;` | 仅用于直接调用绘制 API 的实验。声明后须显式传入数据纹理，桌面节点没有此输入 |

此外可用 `float2 offset;` 这样的声明公开自定义向量输入。变量名是端口 ID，保留内置的 `anchor`、`resolution` 和其他已有参数名。编译后按有效声明绑定，注释不会生成端口。向量到达着色器时转换为两个单精度分量。可用 `float` 等声明自定义标量。参见[向量脚本示例](scripting.zh-CN.md#位置加偏移)。

拖动数值标签时，桌面端按当前播放位置对临时工程求值，复用兼容的解码器、着色器和脚本进程。预览队列合并尚未执行的移动请求。松手提交一次，取消则恢复原画面。保存与导出读取已提交的工程。

构造函数会报告 HLSL 编译错误、保留名称冲突和不支持的资源类型。对 `inputLayer` 和 `inputLayerB` 分别检查声明，按需创建各自的离屏表面。工程中的时间、轨道与命中运算保留在几何路径，避免因不同后端对数据纹理的取值范围处理不同而漏画事件。

## 双输入 HLSL 转场

在[转场图](visual-programming.zh-CN.md)里把「画面 A」「画面 B」「转场进度」分别接到 HLSL 节点的「图层」「图层 B」「转场进度」，再将图层输出接到图输出。下面的着色器用平滑曲线混合两张预乘图层。输入 0 时只显示 A，输入 1 时只显示 B。

```hlsl
Texture2D<float4> inputLayer;
Texture2D<float4> inputLayerB;
float progress;

float4 PSMain(float4 position : SV_Position) : SV_Target
{
    float t = smoothstep(0.0, 1.0, progress);
    float4 a = inputLayer.Load(int3(position.xy, 0));
    float4 b = inputLayerB.Load(int3(position.xy, 0));
    return lerp(a, b, t);
}
```

这里使用切点的进度。两端的片段各有自己的局部时间，转场图没有单一片段时间。若需要在转场开始前就让其中一张图运动，可以在对应片段上设置位置或缩放关键帧。

## 复测

先完成[原生构建](hlsl.zh-CN.md#构建选择后端和发布)，再在仓库根目录运行常规测试。Metal 专项默认跳过。

```sh
dotnet test Tests/NanoVideo.Rendering.Tests -c Release
```

在可用 Metal 的 Mac 上运行以下命令。测试直接创建系统默认 GPU 的命令队列和 Skia Metal 上下文，检查真实渲染后端并从离屏表面读回像素。启用后无法创建 GPU 上下文会导致测试失败。

```sh
NANOVIDEO_TEST_METAL=1 dotnet test Tests/NanoVideo.Rendering.Tests -c Release --logger 'console;verbosity=detailed'
```

## 实测结果

使用 SkiaSharp 3.119.4 在 Apple M5 Max 上运行上述离屏测试。CPU 采用 SwiftShader，GPU 采用 MoltenVK，分别合成到 Skia CPU 和 Metal 表面。

| 数据读取或画面 | CPU | Metal |
| --- | --- | --- |
| `RgbaF32` 原始值 | 全部保留 | 全部保留 |
| `Rgba8888` 定点对照 | 全部保留 | 全部保留 |
| 横条与光效 | 位置、颜色及辉光通过 | 位置、颜色及辉光通过 |

数据探针读取 2 × 2 个相邻记录，覆盖换行、负值、带小数的大坐标和非 1 的第四通道。目标画布带 sRGB 色彩空间。原始浮点读取、定点对照和几何定位在两个后端都必须通过。定点对照将每个样本乘 256 后存为小端有符号整数，一枚纹素承载一个样本，仅用于验证这组输入。

`ScoreProbe.Draw` 使用 1920 × 1080 逻辑画布，测试时为 60 fps。在第 2388、2400、2412 帧读取第 808 行，横条左缘分别为 1020、960、900 像素，宽度保持 300 像素。第 2400 帧触线变色。回拖到 2399 帧再前进一帧，左缘从 965 回到 960。测试还对比无光效的几何基准与合成结果，确认光晕在横条外可见。

另在 macOS 发布包中运行 `NanoVideo.Desktop --verify-preview`。真实 Metal 窗口回读第 2388、2400 和 2412 帧，左缘依次为 1020、960 和 900 像素。此探针需要活动屏幕，验证结束后自动关闭。窗口缩放、连续播放帧率和 Windows GPU 需要单独验收。
