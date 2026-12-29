# HLSL 着色器与离屏渲染

NanoVideo 的独立着色器文件使用 `.hlsl`。可以先从滤镜、转场、顶点与像素、计算四种模板中选一种，再把公共函数放进 `.hlsli`。模板原文在 [HlslTemplates.cs](../src/NanoVideo.Graph/HlslTemplates.cs)。[合成说明](rendering.md)列出了每帧可读取的内置参数。

## 写一个滤镜

下面的像素着色器读取当前图层，让高光随音频能量变化。渲染目标左上角像素的 `position.xy` 为 `(0.5, 0.5)`。将其除以当前 Pass 的输出尺寸，输入和输出尺寸不同时也能按相同位置取样。

```hlsl
Texture2D<float4> inputLayer;
SamplerState linearSampler;
float2 resolution;
float energy;

float4 PSMain(float4 position : SV_Position) : SV_Target
{
    float2 uv = position.xy / resolution;
    float4 color = inputLayer.Sample(linearSampler, uv);
    float highlight = 0.3 * saturate(energy) * exp(-8.0 * abs(uv.y - 0.66));
    return float4(lerp(color.rgb, color.aaa, highlight), color.a);
}
```

图层纹理和输出都使用预乘 RGBA。需要直接读取整数坐标时，可用 `inputLayer.Load(int3(position.xy, 0))`。若坐标可能越界，请自行检查范围，或改用带寻址模式的采样器。

## 入口与资源

| 模板 | 入口与行为 |
| --- | --- |
| 滤镜 | `PSMain` 接收 `SV_Position` 并返回 `SV_Target`。未声明 `VSMain` 时，内置顶点着色器输出全屏三角形和 `TEXCOORD0` |
| 转场 | `PSMain` 读取 `inputLayer`、`inputLayerB` 和 `progress`。示例见[双输入转场](rendering.md#双输入-hlsl-转场) |
| 顶点与像素 | `VSMain` 接收 `SV_VertexID`，每次绘制使用三个顶点，编号从 0 到 2。顶点着色器负责给出裁剪坐标和插值数据，像素着色器读取相应语义 |
| 计算 | `CSMain` 用 `SV_DispatchThreadID` 写入 `RWTexture2D<float4> outputLayer`。运行时读取 `[numthreads(x,y,1)]` 并向上取整派发线程组，着色器负责检查边界 |
| 公共函数 | `INCLUDE` 模板提供带头文件保护的亮度函数。由工程在编译前展开引用 |

`RuntimeEffectPass` 默认运行像素入口。只检测到 `CSMain` 时自动运行计算入口。一个文件可声明多个入口，材质 Pass 显式设置 `ComputeEntry` 时优先执行计算入口，也可通过 `VertexEntry` 和 `PixelEntry` 指定图形入口。

工作台按材质当前启用的 Pass、入口和关键字组合检查着色器。共用一份 `.hlsl` 的两个材质可以启用不同组合。某个组合编译失败时，检查使用该材质的时间线，其他组合可继续使用。相对路径的 `#include` 从引用文件所在目录解析，错误会尽量定位到实际的 `.hlsli` 文件和行列。修改包含文件或切换关键字后，应重新检查材质的纹理输入，再比较预览和导出。

```hlsl
Texture2D<float4> inputLayer;
SamplerState linearSampler;
RWTexture2D<float4> outputLayer;
float2 resolution;

[numthreads(8, 8, 1)]
void CSMain(uint3 id : SV_DispatchThreadID)
{
    if (any(id.xy >= uint2(resolution))) return;
    float2 uv = (id.xy + 0.5) / resolution;
    outputLayer[id.xy] = inputLayer.SampleLevel(linearSampler, uv, 0);
}
```

- 普通参数可以是 HLSL 全局变量或 `cbuffer` 成员，支持 32 位 `float`、`int`、`uint` 和对应的 2、3、4 分量向量。参数名区分大小写。反射结果来自编译产物，编译器裁掉的资源不会出现。直接调用时，新一帧未提供的普通自定义值会清零。
- 纹理使用 `Texture2D<float4>`。未绑定的图层和自定义纹理读作透明黑。`score` 要求调用方提供原始纹理。单独声明的 `SamplerState` 默认使用线性过滤和边缘钳制。名称或材质采样设置包含 `Point`、`Nearest` 时使用最近邻，包含 `Repeat`、`Wrap` 时重复，包含 `Mirror` 时镜像重复。匹配忽略大小写。
- 只读的 `StructuredBuffer<float>`、`StructuredBuffer<float2>`、`StructuredBuffer<float3>` 和 `StructuredBuffer<float4>` 可在顶点、像素和计算阶段使用。通过 `MaterialAsset.Values`、实例参数或 `RuntimeEffectPass.Draw(values: ...)` 按元素顺序传入连续的 `float[]`。每个缓冲区至少要有一个完整元素。运行时根据 SPIR-V 的步长补齐对齐字节。缓冲区由数据提供方绑定，在普通参数面板中隐藏。
- 暂不绑定自定义结构体、可写缓冲区、矩阵、常量数组、推送常量、额外写入纹理或外部顶点缓冲区。渲染使用单采样、单级纹理。图形输出默认采用 RGBA8，计算输出和材质中间 Pass 采用 RGBA32F。后续合成到普通 8 位画布时仍会发生量化。

材质程序会把最后一个启用的 Pass 之前的各阶段结果直接作为浮点图像传给后续阶段。手动拼接 Pass 时，使用 `new RuntimeEffectPass(source, highPrecision: true)`，并将结果绘制到 `SKColorType.RgbaF32`、`SKAlphaType.Premul` 的 Skia 表面。计算目标在派发前会清空为透明黑，以免保留上一帧中写过的像素。

### 用一维缓冲区按二维坐标取样

下例假定数据按行排列，每个元素是一组三分量颜色，`columns` 指定每行的元素数。计算索引前先检查范围，以便处理最后一行不足和超出数据范围的像素。

```hlsl
StructuredBuffer<float3> colors;
uint columns;

float4 PSMain(float4 position : SV_Position) : SV_Target
{
    uint count, stride;
    colors.GetDimensions(count, stride);
    uint2 p = uint2(position.xy);
    if (columns == 0 || p.x >= columns) return 0;
    if (p.y > (count - 1) / columns) return 0;
    uint index = p.y * columns + p.x;
    if (index >= count) return 0;
    return float4(colors[index], 1);
}
```

运行时会在创建管线前校验资源类型及顶点和像素阶段的接口，并检查设备对纹理尺寸、描述符、计算线程组及缓冲区范围的限制。读取结构化缓冲区需要设备支持 `robustBufferAccess`。着色器仍应自行检查索引、图像边界和循环终止条件。

## 构建、选择后端和发布

先按[构建步骤](../README.md)准备本机 SDK。在仓库根目录运行以下命令。

```sh
pwsh -NoProfile -File ./build-native.ps1 -Configuration Release
dotnet restore NanoVideo.sln
dotnet build NanoVideo.sln -c Release --no-restore
```

[原生构建](../native/rendering/CMakeLists.txt)按 SHA256 下载并缓存 DXC 接口、SPIRV-Reflect、SPIRV-Headers 及 Vulkan-Headers，默认目录为 `.dependencies/hlsl/`。用于复核干净构建的独立 CMake 入口支持通过 `-DNV_HLSL_HEADERS=...` 更换缓存目录。运行库由 [NuGet 版本清单](../Directory.Packages.props)锁定。编译使用 DXC 的 HLSL 2021 模式，将 Shader Model 6.0 入口编译为面向 Vulkan 1.1 的 SPIR-V。仅在开发时可通过 `NANOVIDEO_GLSLC` 显式指定外部 glslc 可执行文件，便于测试 shaderc。默认链路保留 DXC 原始诊断。

[RuntimeEffectPass](../src/NanoVideo.Rendering/RuntimeEffectPass.cs) 在构造时编译并反射各阶段，在首次绘制时创建管线。默认 `ShaderBackend.Auto` 先尝试 GPU，初始化失败或绘制中设备报错时尝试 SwiftShader，并在 `FallbackReason` 中保留原因。也可以用 `Gpu` 或 `Cpu` 强制指定后端，强制模式的失败会直接报告。首次成功绘制后，`Backend` 表示实际使用的后端。

| 运行环境 | 图形设备 | CPU 后备 |
| --- | --- | --- |
| macOS arm64 | 随包的 MoltenVK，通过 Metal 执行 | 随包的 SwiftShader |
| Windows x64 | 系统 Vulkan 加载器和显卡驱动 | 随包的 SwiftShader |

原生库直接从目标驱动获取 Vulkan 入口，应用无需修改进程的 Vulkan ICD 环境变量。每个 Pass 复用已创建的管线、描述符、图像和传输缓冲区，尺寸变化时重建对应图像。连续排列且格式一致的 CPU 图像会直接用于上传，带行填充或需要格式转换的图像先由 Skia 重排。Skia 画布和 Vulkan 使用各自的设备。当前每个 Pass 都经过主机内存上传和同步回读，多 Pass 需要分别计入这些开销。

`scripts/publish.ps1` 会核对动态库、导出入口、平台架构和依赖，将各平台运行库摘要写入发布清单，并收集包许可和原生第三方声明。Windows 平台的 GPU 驱动由系统提供。详见[第三方组件说明](../THIRD-PARTY-NOTICES.md)。

## 验证和计时

```sh
dotnet test Tests/NanoVideo.Rendering.Tests -c Release --no-build
NANOVIDEO_TEST_METAL=1 dotnet test Tests/NanoVideo.Rendering.Tests -c Release --no-build
NANOVIDEO_TEST_METAL=1 dotnet test Tests/NanoVideo.Rendering.Tests -c Release --no-build --filter FullyQualifiedName~HlslTimingTests --logger 'console;verbosity=detailed'
```

[渲染测试](../Tests/NanoVideo.Rendering.Tests/HlslPipelineTests.cs) 在 SwiftShader 上绘制全部 30 个内置转场的首帧、中间帧和尾帧，检查首尾颜色。独立测试覆盖自定义入口、顶点与像素阶段共享常量、纹理和采样器、非整数组大小的计算任务、尺寸改变和缺失参数重置。[中间结果测试](../Tests/NanoVideo.Rendering.Tests/HlslIntermediateTests.cs) 使用两个连续 Pass，核对负值、174000.25 和 0.125 能否跨越 Vulkan 与 Skia 边界后保留，还会检查缩放和按关键字启用的 Pass。[资源测试](../Tests/NanoVideo.Rendering.Tests/HlslResourceTests.cs) 覆盖不兼容的着色器接口、已释放的纹理、动态缓冲区大小和阶段绑定。设置 `NANOVIDEO_TEST_METAL=1` 后，Mac 还会在 MoltenVK 上运行各个模板、精度和计时测试。

2026-12-29 在 Apple M5 Max、macOS 27.3、.NET 10 Release 上单独运行 [HlslTimingTests](../Tests/NanoVideo.Rendering.Tests/HlslTimingTests.cs)。两组都使用 RGBA8 输入。1080p 执行一遍滤镜模板，4K 连续执行三遍，保留两个全尺寸 RGBA32F 中间结果。首次耗时包括编译、创建管线和第一次绘制。每帧计时包含读取输入、Vulkan 上传与执行、同步回读和最终 Skia 画布合成。

| 尺寸与负载 | 后端 | 首次 | 后续采样数 | 后续中位数 | 后续 P95 |
| --- | --- | ---: | ---: | ---: | ---: |
| 1920 × 1080，单 Pass | MoltenVK | 50.32 ms | 60 | 1.25 ms | 1.50 ms |
| 1920 × 1080，单 Pass | SwiftShader | 40.60 ms | 60 | 4.83 ms | 5.96 ms |
| 3840 × 2160，三 Pass | MoltenVK | 104.57 ms | 20 | 17.72 ms | 20.33 ms |
| 3840 × 2160，三 Pass | SwiftShader | 171.61 ms | 20 | 56.05 ms | 60.96 ms |

在相同的 4K 负载下，原先逐遍清空 Skia 表面、绘制并拍摄快照的实现，中位数为 GPU 36.83 ms、CPU 70.60 ms。现在由下一遍直接读取不可变图像。以上是单机单次实测，未计入时间线求值、视频解码、窗口显示和编码。

macOS 上还在省略 MoltenVK 的独立测试目录验证了 CPU 自动后备。未人为制造运行中的 GPU 设备丢失。Windows x64 已通过 Zig 0.15.2 的 `x86_64-windows-gnu` 交叉编译及 DLL 链接检查，尚未在 Windows 主机运行或验证安装包。
