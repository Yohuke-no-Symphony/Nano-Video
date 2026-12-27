# 桌面版验收记录

本轮在 Apple M5 Max、macOS 27.3、.NET SDK 10.0.404 上执行。以下命令从仓库根目录运行。参考作品使用本机已有文件，仓库与发行包只包含通用功能、模板和节点组。

## 构建与回归

```sh
dotnet build VisualMusic.sln -c Release
VISUAL_MUSIC_TEST_METAL=1 VISUAL_MUSIC_TEST_VIDEOTOOLBOX=1 VISUAL_MUSIC_TEST_1080P=1 \
  dotnet test VisualMusic.sln -c Release --no-build
```

本轮另行指定了 `VISUAL_MUSIC_MARCH_SCORE`、`VISUAL_MUSIC_SUITE_MIDI`、`VISUAL_MUSIC_SUITE_AUDIO` 和 `VISUAL_MUSIC_SUITE_FEATURES`。缺少本机素材或硬件时，条件测试会跳过。参考文件见[横条谱](../march-effects.md)和[弧形光轨](../suite-effects.md)。

Release 构建 0 警告、0 错误。9 个测试项目共通过 238 项，0 失败，0 跳过。各项数量为 Architecture 4、Core 9、Application 27、Media 18、Graph 20、Scripting 24、Rendering 25、Export 31、Desktop.Ui 80。Rider 对产品解决方案报告 0 个错误。

- 无头交互覆盖脚本零引用创建、多实例同步、删除实例后重新打开和复用、外部文件冲突、目录变化、端口修改与撤销。另有独立脚本工程的真实编译测试。
- 原生工作台检查了 1600 × 1020 窗口中的素材树、停靠面板、层级节点库、脚本创建和添加实例。原生探针使用临时工程和独立布局。
- 从 macOS 发行包为一个含 4 份 C# 和 1 份 SkSL 的本机工程生成 `VisualMusic.Scripts.csproj`，用 .NET 10 编译成功。SkSL 由应用实际渲染验证。IDE 联动测试直接修改磁盘文件，尚未逐项验收 Rider 在独立脚本工程中的交互。

```sh
dotnet build Tests/VisualMusic.Desktop.Ui.Tests -c Release -p:VisualMusicNativeCheck=true
dotnet Tests/VisualMusic.Desktop.Ui.Tests/bin/NativeCheck/Release/net10.0/VisualMusic.Desktop.Ui.Tests.dll "$PWD/artifacts/native"
```

## 原生预览

在自包含 macOS 包中运行 `VisualMusic.Desktop --measure-preview <工程.vmusic>`。两个工程均使用内置节点，测量时未启用用户绘图脚本。1920 × 1080、60 fps 工程在 960 × 540 逻辑尺寸、2 倍缩放的 Metal 预览窗口中各播放 5 秒，再依次跳转 37 次。首次使用新的工程缓存目录，再次运行时复用缓存。操作系统文件缓存保留。首帧从托管入口起算。

| 工程 | 缓存 | 首帧耗时 | 5 秒内完成 | 帧率 | 跳转 p95 |
| --- | --- | ---: | ---: | ---: | ---: |
| 环形频谱与横条谱 | 首次 | 2490 ms | 300 / 300 | 60.0 | 11.61 ms |
| 环形频谱与横条谱 | 复用 | 797 ms | 300 / 300 | 60.0 | 11.78 ms |
| 弧形光轨舞台 | 首次 | 3361 ms | 300 / 300 | 60.0 | 12.92 ms |
| 弧形光轨舞台 | 复用 | 1385 ms | 299 / 300 | 59.8 | 12.57 ms |

最后一项的第 300 帧在计时窗口之后完成。此测试包含求值、Avalonia 调度和 Skia 同步完成，不包含音频设备、鼠标事件或显示器扫描。脚本计算量、分辨率和 GPU 会影响实际帧率。

## 画面与音画同步

- 在迁移作品专属背景动画之前，两个基准工程分别导出 17,460 和 58,502 帧的 1080p60 完整视频，均已解码检查。横条谱每 12 帧移动 60 像素，主音轨的 13,642 个 AAC 包与源文件逐包核对。弧形光轨在五章、六个乐器组共抽查 29 个起音，实测全部命中目标帧。五处频谱最佳相关偏移均为零帧。
- 作品专属动画迁入工程脚本后，对比迁移前后第 8、203、395、547、927 秒的未压缩画面，RGB SSIM 为 0.999929 至 0.999958。另按同一组起点渲染每段 4 秒的预览，共 1,200 帧，H.264 和 AAC 均完整解码。对各段中部取 2.5 秒单声道样本，与原始音轨相应时段比对，在正负 64 个样本及正负 6 个整帧的候选偏移中，五段最佳偏移均为零。脚本版仅核对上述片段，未重新渲染全长。
- 通用舞台回归测试在没有标题的条件下变更场景序号及锚点，检查画面逐像素一致。脚本集成测试验证双窗频谱数组、变体编号、画布尺寸、场景时间和锚点传入绘图进程。

## 发布与边界

两份压缩包各含 8 个工程模板和 8 个独立节点组。macOS arm64 包通过本地临时签名校验，在受限 PATH、无外部 .NET 运行时的环境中完成 Metal 预览和两个示例的命令行导出。未授权的代码被拦截，授权后导出的 180 帧示例及无需授权的 90 帧示例分别与测试成片逐字节一致。

Windows x64 包已检查归档、PE 架构、运行时配置和资源。Windows 实机运行、系统音频设备试听、全新机器安装以及 Developer ID 签名和公证尚未验收。构建方法见[桌面应用打包](../publishing.md)。
