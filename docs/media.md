# 媒体、混音与独立采样

## 工具位置

从源码运行时，先按照[构建说明](../README.zh-CN.md#从源码运行)准备依赖并编译原生库。`NanoVideo.Media.Interop` 在应用或导出 Worker 所在目录加载 `libnanovideo_media.dylib` 或 `nanovideo_media.dll`，检查 ABI 及所链接 FFmpeg 组件的版本。原生库负责音视频解码、系统音频输出、视频编码和封装。

`ffprobe` 用于素材探测、双窗频谱采样率查询和成片检查。`ffmpeg` 用于导出音频准备及测试素材生成。Windows 使用对应的 `.exe`。依次检查环境变量 `NANOVIDEO_FFPROBE` 和 `NANOVIDEO_FFMPEG` 指定的相应工具、应用同目录、应用旁的 `tools/` 和 `PATH`。显式指定的程序不存在时会直接报错。

## 导入与视频取帧

从系统拖入素材库只登记素材。拖到通用轨道才会创建片段。视频自带原声默认参与混音，分离原声时自动关闭视频片段的声音。两个片段可引用同一视频文件，各自保留起点和裁切范围。

`MediaProbe.ReadAsync` 获取时长、流类型和旋转后的显示尺寸，并排除音频文件的嵌入封面。`VideoSource.GetFrameAsync` 接收片段换算后的源时间，按解码帧的显示时间戳选择当前画面。可变帧率素材在相邻帧之间保持上一帧。连续播放复用解码器，缓存未命中的回跳和远距离跳转从关键帧重新解码。缓存默认 64 MiB，至少容纳两帧，以便确定显示区间。关闭工程时取消在途请求并释放原生会话和缓存。

预览和导出使用相同的取帧接口，分别从本机设置和时间线设置读取解码模式。每份素材独立选择后端。

| 模式 | 取帧行为 |
| --- | --- |
| 自动 | 尝试硬件解码。首帧交付前检测到硬件初始化、格式协商或读回失败时，该素材改用 CPU。已交付后发生错误直接报告。 |
| CPU | 使用 FFmpeg 软件解码器。带透明标记的 WebM 由 libvpx 读取独立的 Alpha 数据。 |
| GPU | 必须获得真实硬件帧并成功读回。无法保持源位深、色度采样或 Alpha 时，报告素材路径和后端。 |

macOS 使用 VideoToolbox 并核实系统的硬件加速属性。Windows 优先使用 D3D11VA，扩展色度或高位深 HEVC 和 ProRes 4444 / XQ 可使用 Vulkan，实际支持范围取决于显卡、驱动和源格式。`VideoSource.Backend` 在成功取帧后给出实际后端，自动回退时可读取 `FallbackReason`。

解码器以视频流起点为时间零点。音频流相对视频流的偏移由混音器应用一次。视频按显示矩阵处理 90° 的整数倍旋转，依据色彩标记和范围转换至 sRGB 的 BGRA8888，保留非预乘透明度。素材具有不兼容的位深、显示角度或辅助色彩元数据时会明确报错。

## 时间线混音

`AudioMix` 把各可听音轨的音频片段混为 48 kHz 双声道浮点 PCM。片段的起止时间、源入点、速度、音量、淡入淡出和音量曲线共同决定输出。片段曲线按片段内时间求值，轨道及上级组的音量曲线按时间线绝对时间求值。静音或独奏会改变混音。片段间的空白填静音，各声道累加完再限幅。

把全曲音符下落或频谱放在独立视觉轨的特效片段上，分别绑定 MIDI 轨和音轨。分析读取所绑定片段对应的源时间，独立于混音的音量、静音和独奏。调整其他视觉轨上的转场不会移动这些采样位置。若移动或裁切采样源本身，特效也会读到对应的新位置。

## 分析

`AudioSource.LoadAsync(path, token)` 选择首条音轨，以 48 kHz 单声道 32 位浮点格式写入临时缓存。声道混合的总增益限制在 1，避免两个相同声道额外放大电平。每分钟缓存约 11.52 MB。调用方应在预览和导出都不再使用该源后调用 `Dispose()`，释放句柄并删除临时缓存。

- `Analyze(seconds, bands)` 以给定位置为中心读取 2048 个样本，约 42.67 ms。时间在素材范围外时返回静音。窗口跨越首尾时以零补齐。不同线程按文件偏移独立读取，可同时跳转预览和逐帧导出。
- `Energy` 为线性 RMS。其余三个数组各有 `bands` 个元素。`Spectrum` 采用 Hann 窗、FFT 和对数频带峰值，`Waveform` 为每段中心的有符号采样，`Envelope` 为每段绝对峰值。
- `GetWaveform(points, token)` 从头扫描缓存，返回整首音频的绝对峰值概览。长文件应在后台生成一次，再由界面复用。

## 双窗频谱

接入「双窗频谱」节点后，预览和导出都等整曲分析完成。首次打开时，工作台依次显示缓存检查、立体声解码、频谱计算、全曲归一化和缓存保存。百分比只表示已完成双窗变换的帧数占总帧数的比例。带有 C# 绘制节点的工程还会在预览区显示首帧准备状态。

`DualWindowSpectrum` 通过 `ffprobe` 获取源采样率，通过原生解码器按源采样率读取立体声。相邻帧共用一块采样数据，按有理帧率定位各帧的 8192 点和 2048 点 Hann 窗。macOS 优先使用 Accelerate 的双精度复数变换，其他平台或无法创建原生变换计划时使用托管 FFT。两条路径都合并左右声道功率，按全曲各频段的 99.6 百分位归一化，最后按时间顺序计算包络。

原生解码启用第 2 版 PCM 和频谱缓存键，旧版结果会在下次分析时重新生成。工作台在 `caches/audio/` 中分别保存单声道分析数据和立体声混音源，同一素材的多个片段可复用对应的缓存。完整双窗结果保存在 `caches/spectrum/`。频谱缓存按源文件内容、帧率和算法版本区分，命中后直接校验读取。取消分析不会留下可被误用的半成品。更换音频、改变帧率或校验失败会重新计算。

## 播放时钟

`AudioPlayer.Play(mix, seconds, endSeconds)` 从时间线的绝对位置播放到指定终点。预览按块调用 `AudioMix.Read`，[导出](export.md)通过 `AudioMix.WriteAsync` 使用相同的采样和混音规则。无可听片段时使用单调时钟推进画面。素材试听使用 `AudioPlayer.Play(path, seconds)`，以第一帧音频作为定位起点。

有声播放时，C# 在后台以最多 4096 帧为一块准备 PCM。系统输出队列上限为 12000 帧，相当于 48 kHz 下的 250 ms。macOS 使用 CoreAudio，Windows 使用 WASAPI。播放器依据设备已播放的媒体采样帧更新 `PositionSeconds`。仍在排队的帧和设备欠载时补入的静音都不会推进时间线。

暂停时保存已播放的位置并释放设备队列，继续或跳转时从目标位置建立新队列。尾部排空后 `IsPlaying` 变为假。遇到设备切换或时钟错误时播放停止，可通过 `Error` 获取原因。调用 `Stop()` 清除播放源并归零，关闭工程时释放播放器。

## 验证

在仓库根目录运行对应的 Release 构建后执行以下测试。

```sh
dotnet test Tests/NanoVideo.Media.Tests -c Release
dotnet test Tests/NanoVideo.Export.Tests -c Release --filter FullyQualifiedName~MasterTrackTests
```

常规测试生成 WAV、FLAC、变帧率视频、10 位 HEVC 和透明素材。可控设备用于验证未播放的队列、设备断开、定位和末尾排空。启用下列环境变量可进一步检查真实硬件。

| 环境变量 | 检查项目 |
| --- | --- |
| `NANOVIDEO_TEST_AUDIO_DEVICE=1` | 在默认音频设备上播放全零采样，检查时钟递增、暂停、恢复、定位及停止。 |
| `NANOVIDEO_TEST_VIDEOTOOLBOX=1` | 在 Mac 上要求 H.264 和 10 位 HEVC 实际输出 VideoToolbox 硬件帧。 |
| `NANOVIDEO_TEST_D3D11VA=1` | 在 Windows 上要求 H.264 实际输出 D3D11VA 硬件帧。 |
| `NANOVIDEO_TEST_VULKAN=1` | 在支持相应配置的 Windows 设备上要求 ProRes 4444 实际使用 Vulkan 并保留 Alpha。 |
| `NANOVIDEO_SPECTRUM_AUDIO` 与 `NANOVIDEO_SPECTRUM_FEATURES` | 使用本地音频和参考特征文件核对整曲双窗分析结果。 |

## 代码来源

视频会话、颜色解析、硬件读回、音频解码与系统音频设备代码移植自 [AegiNext 的 native 目录](https://github.com/Yohuke-no-Symphony/Aegisub-NEXT/tree/dc09609d4965f10d496a780c859d26b3b7b3d2c0/native)，沿用 GPLv3。各移植文件标注了原相对路径和提交。NanoVideo 适配了独立 C ABI、版本校验、旋转、直通 Alpha、音频相对时间与声道混合，并使用本仓库的 CMake 目标和 SDK。构建不依赖 AegiNext 源码目录。
