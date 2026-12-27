# MP4 导出

在「文件 → 导出视频」或[命令行](../README.md)导出 MP4。工程须有主音轨，画布宽、高须为偶数。默认导出主音轨全长。设置[入点和出点](timelines.md)后只渲染当前时间轴的选段，音频从入点截取，章节时间换算到成片起点。分轨用于分析与试听，不混入成片。

## 渲染与写入顺序

桌面和命令行都由 `VideoExport.RunAsync` 使用工程快照和预览共用的 `FramePipeline`，在 CPU 离屏画布上渲染预乘 BGRA 帧。帧号从零开始，时间按帧率分子和分母计算。选择硬件编码只影响视频压缩。

- 当求值管线没有 C# 工作进程和 SkSL 效果时，可并行绘制多帧。并行度按处理器数的一半和可用内存的 1/32 能容纳的整帧数取较小值，至少 1、至多 6。含这些工作进程或效果时按单帧执行。
- `FfmpegVideoWriter.ExportAsync` 的 `parallelism` 默认是 1。并行时 `OrderedFrames` 限制在途帧数，始终按帧号写入 FFmpeg。每个在途帧占用独立缓冲区，管道写完该帧后才可复用这块内存。

## 编码选项

`VideoExportOptions` 暴露以下设置。

| 设置 | 行为 |
| --- | --- |
| `Codec` | 默认 H.264，亦可选 HEVC。软件编码分别使用 FFmpeg 的 libx264 和 libx265。两种格式均使用 BT.709 色彩矩阵，HEVC 写入 hvc1 标签。 |
| `PreferHardware` | 在 macOS 上按目标尺寸试编码一帧。VideoToolbox 可用时通过 NV12 输入硬件编码器，否则使用软件编码器。Windows 使用软件编码器。 |
| `FfprobePath` | 可指定 ffprobe 路径。默认先查找与 ffmpeg 同目录的程序，再从 PATH 查找。 |
| `CopyCompatibleAudio` | 默认开启。MP4 或 M4A 中从零开始且播放长度匹配的 AAC 直接封装，允许解码末端的一包填充。其余输入由原始主音轨转为 AAC，按目标时长截断或在尾部补静音。分析与独听状态不改变导出音轨。 |
| `Chapters` | 按递增时间传入 `VideoChapter`，单位为秒。标题支持中文、换行和元数据特殊字符。时间四舍五入到毫秒，每章结束时间取下章起点或片尾。空列表不带入源文件中的章节。 |
| `Overwrite` | 默认拒绝覆盖。用户确认后可替换已有目标，仍会检查主音轨和原目标的大小与修改时间。 |

导出需要 ffmpeg 和 ffprobe。源文件保持只读，输出与章节暂存文件位于目标目录。只有编码成功且文件检查通过才将临时视频移动到最终路径。取消会终止本次 FFmpeg 进程并清理临时文件。进度值到 1 时，输出已经可用。硬件编码前的能力检测不保证所有后续编码都会成功，实际编码错误会直接返回。

## 验证

```sh
dotnet test Tests/VisualMusic.Export.Tests -c Release
```

在具备 VideoToolbox 的 Mac 上，以下命令额外要求两个硬件编码器都实际启用，并以 1080p60 验证 600 帧的管道写入和音频工程导出。

```sh
VISUAL_MUSIC_TEST_VIDEOTOOLBOX=1 VISUAL_MUSIC_TEST_1080P=1 \
dotnet test Tests/VisualMusic.Export.Tests -c Release --logger 'console;verbosity=detailed'
```

测试使用独立的临时音频与视频文件，核对 44.1 和 48 kHz 立体声、分数帧率、AAC 包数据及时间戳、章节标题、解码、进度、取消、渲染失败与覆盖保护。管道用例中的简易图形用于测量写入和编码，其用时不代表实际工程中节点求值和光效绘制的成本。
