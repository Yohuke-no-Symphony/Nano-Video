# 时间线、配乐和可复用效果验收

[English](creative-editing.md) · 简体中文

环境为 Apple M5 Max、macOS 27.3 arm64、.NET SDK 10.0.404，使用 Release 配置。案例使用临时工程、[《夜航》](../creator-workflow.zh-CN.md)普通版和可编程版，以及测试生成的校准音频。以下是本轮选定范围的结果。整套解决方案、其他平台和硬件编码的验证另计。

## 复跑

先按 [README](../../README.zh-CN.md) 准备原生依赖、FFmpeg 和 .NET 包。在仓库根目录运行下列命令。筛选按测试全名的子串匹配，本轮 6 个项目共通过 272 项，失败和跳过均为 0。

| 项目 | 通过 | 覆盖范围 |
| --- | ---: | --- |
| Desktop.Ui | 119 | Avalonia 无头交互、检查器、换曲、效果窗口、历史与批量编辑 |
| Timeline | 50 | 关键帧、剪辑、跟拍、曲线与驱动 |
| Export | 40 | 预览取样、混音、工程重开、导出和解码对照 |
| Application | 39 | 属性、时间线文件与效果包 |
| Graph | 20 | 图接口、子图与向量 |
| Core | 4 | 向量曲线 |

```sh
run_creative_tests() {
  project=$1
  shift
  filter=$(printf 'FullyQualifiedName~%s\n' "$@" | paste -sd '|' -)
  dotnet test "Tests/NanoVideo.$project.Tests" -c Release --no-restore -m:1 -nr:false \
    -p:NuGetAudit=false --filter "$filter"
}
run_creative_tests Desktop.Ui \
  TimelineNavigationTests TimelinePanelTests TimelineKeySelectionTests TimelineWorkspaceTests \
  TimelineAudio WorkbenchMenuTests VectorInspectorTests VectorBlackboardTests \
  PreviewEditTests LayerEditingTests MusicReplacementWindowTests MusicEditorTests \
  LayerEffectWindowTests LayerEffectHistoryTests SubgraphEditorTests BatchIsolationTests \
  BatchHistoryTests BlackboardTests
run_creative_tests Timeline \
  BeatFollowTests KeyframeBatchTests EffectInputsTests TimelineEditTests \
  VectorTimelineTests PropertyFrameTests DriverBakeTests TimelineEngineTests \
  ClipSlicingTests ClipTransferTests
run_creative_tests Export \
  MusicReplacement MusicSignalsTests MusicDriverPipelineTests TimelineRangeTests \
  NightVoyageRenderTests LayerEffectTests LayerEffectInstanceTests EffectDefaultTests \
  GraphInputReferenceTests AssetPackageExportTests BlackboardPipelineTests
run_creative_tests Application \
  AssetPackageTests CompositionPropertyTests TimelineFilesTests
run_creative_tests Graph \
  EffectGraphTests GraphBlackboardTests SubgraphTests VectorGraphTests
run_creative_tests Core \
  VectorCurveTests
```

### 原生窗口和无头窗口

[TimelineGestureProbe](../../Tests/NanoVideo.Desktop.Ui.Tests/TimelineGestureProbe.cs)只使用独立窗口和临时工程。它通过 Avalonia 的指针事件执行手势，在窗口中加载实际预览，使用 `RenderTargetBitmap` 留图。原生窗口以 2 倍缩放运行，无头模式使用 1 倍缩放。截图按逻辑尺寸保存。两种模式的断言均通过。本次没有用物理鼠标逐项操作，也未在 Windows 上复测。

```sh
ui=Tests/NanoVideo.Desktop.Ui.Tests
dotnet build "$ui" -c Release --no-restore -m:2 -nr:false -p:NanoVideoTimelineProbe=true
probe="$ui/bin/TimelineProbe/Release/net10.0/NanoVideo.Desktop.Ui.Tests.dll"
out=$(mktemp -d)
dotnet "$probe" "$out/headless" --headless
dotnet "$probe" "$out/native" --native
```

原生窗口需要可用的显示器。本轮有两次启动在 `Avalonia.Native` 初始化时报告 `RenderTimer` 错误 `-6661`，尚未进入测试。用 `caffeinate -du -t 45 dotnet "$probe" "$out/native" --native` 短时保持屏幕唤醒，复跑通过。两种模式都输出 `clips.png`、`keys.png`、`move.png`、`chapter-conflict.png`、`replace-music.png`、`extract-effect.png` 和 `new-effect.png`，完成后探针关闭窗口。

## 复核步骤与实测结果

### C2 主时间线手势

1. 暂停在第 10 秒，从末轨下方空白处向左上框选画面和音频。松开选中两个片段。在第 20 秒普通轨道空白处单击，清空选择，播放头仍在第 10 秒。空轨可作为粘贴目标。
2. 在时间刻度第 11 秒按下，移至轨道区的第 15 秒，在第 12 秒松开。记录到 11 → 15 → 12 秒，开始和结束各一次。标记行、概览、属性行及轨道空白不开始拖动播放头。
3. [TimelineNavigationTests](../../Tests/NanoVideo.Desktop.Ui.Tests/TimelineNavigationTests.cs)还覆盖取消、失去指针捕获、切换文档和播放中操作。框选保留播放位置，键盘粘贴使用播放头，右键粘贴使用指针位置。

### C3 关键帧和曲线

展开位置与缩放，跨行框选两个键，向右拖动一秒。拖动过程没有提交编辑，松开后只提交一次，两个键仍处于选中状态。第一个键由局部第 2 秒移到第 3 秒，播放头保持在第 10 秒。[KeyframeBatchTests](../../Tests/NanoVideo.Timeline.Tests/KeyframeBatchTests.cs)检查共享时刻和两个分量的独立曲线，锁组、过期的目标、越界或占用时整组取消。

[BatchIsolationTests](../../Tests/NanoVideo.Desktop.Ui.Tests/BatchIsolationTests.cs)额外检查三次预览只产生一条手工历史。随后一次批量改两段文字，撤销这批文字编辑时保留新键时刻，再撤销才恢复原时刻。重做两次恢复两组结果。重新附加同一工程、回调直接修改数组或字典后抛错、批量触及锁组下的子轨都未发布无效结果。

### C7 换曲

在 24 秒配乐上选「更换配乐」，用另一段音频的第 60 至 84 秒覆盖原区间。先不指定跟拍目标，检查配乐片段标识、时长、画面剪辑和章节时间保持不变。共用同一控制器的输入只勾选一部分，跟随者读取新的配乐轨道，其他输入继续读取原文件。源长度不足时不能确认。切换来源后取消不改工程。

[MusicReplacementRangeTests](../../Tests/NanoVideo.Export.Tests/MusicReplacementRangeTests.cs)在 85 秒、48 kHz 校准文件的 60.25 秒和 62 秒放置两个脉冲。保存重开后，第 2 秒映射到源第 62 秒。与整段源文件在第 60 至 84 秒播放相比，24 fps 下的第 0、6、12、48 帧驱动值与选定像素一致，前三秒立体声混音逐采样一致。实际导出的 MP4 中，第二章从 0.25 秒开始，解码音频首个超过阈值的采样落在第 12,000 个采样前后两点内。

### C8 本次换曲指定跟拍

在《夜航》选中第 8 秒的「月升」，选择「换曲时跟随节拍」，从 120 BPM 改为首拍同为零的 96 BPM。预览指向第 10 秒，原片该位置已有「夜风」，整组移动被拒绝。只有明确选「只换配乐」才会在保留时间的情况下换曲。在独立副本移除冲突章节后，「月升」移动到第 10 秒，作品仍长 24 秒。普通版和可编程版均核对其他时间线、配乐来源、撤销、重做及保存重开。

[BeatFollowTests](../../Tests/NanoVideo.Timeline.Tests/BeatFollowTests.cs)把第 4 秒开始的标题和局部 0.4 秒的键同时加入跟拍，重复选择同一目标。标题移到第 5 秒，指定键落在全局 5.5 秒、局部 0.5 秒，未选中的键仍在局部 0.8 秒。还核对效果起点、非等距节拍、源入点、音轨偏移和播放速率。拍点覆盖不足、置信度低、同轨重叠、转场失效、锁轨或键冲突时不移动其他对象。

### C10 公开参数和实例

1. 把同一个星光效果分别应用到星屑和片头预合成。将 `gain` 默认值从 0.38 改为 0.7，两个实例同步变化。给片头单独设为 0.25，再把图默认值调回 0.38，片头仍是 0.25。恢复继承后两者均为 0.38，画面与基准逐像素一致。仅让片头跟随新曲时，原实例和共享预合成未被改写。
2. [EffectInputsTests](../../Tests/NanoVideo.Timeline.Tests/EffectInputsTests.cs)区分基础值继承、解除驱动、移除关键帧和完整重置。无头窗口对媒体输入另测显式断开和恢复图默认值。错误媒体类型、缺少来源和无效附加来源都不能挂载。滤镜实际默认值 0.86 同时用于预合成字段和属性求值。
3. [EffectDefaultTests](../../Tests/NanoVideo.Export.Tests/EffectDefaultTests.cs)与 [GraphInputReferenceTests](../../Tests/NanoVideo.Export.Tests/GraphInputReferenceTests.cs)分别修改输入名称与顺序，检查实例仍跟随原标识。删除在用输入会列出引用。重绑定到兼容端口后再次删除，核对驱动、烘焙和参数地址。跨时间线重绑定保留预合成实例的 0.27 覆盖值，外层轨道锁定时整次操作取消。

### C11 从图层提取与从零创建

用可编程版《夜航》验证。右击星屑图层，提取组件、驱动、星轨滤镜和星光材质，保留位置关键帧。默认关联后，原片段只保留一个外层实例，处理步骤各执行一次。选择「只保存效果」会保留原片段的全部步骤。另从项目菜单和节点工具栏打开同一个编辑窗口。取消没有文件或历史，确认空白直通图后生成工程文件，在实例清单中显示零个实例。

从零组装时将 RMS 送入组件的 `energy`，输入上限设为 0.029，起音 24 ms、衰减 350 ms，以 `light` 相乘驱动不透明度，依次启用滤镜和材质。设置 `gain` 为 0.38，确认其余参数为 0.86 和 0.76。[LayerEffectWindowTests](../../Tests/NanoVideo.Desktop.Ui.Tests/LayerEffectWindowTests.cs)比较组装与提取两路的第 0、90、239、719 帧，逐像素相同。效果定义不携带试调图层、原图层、测试图片和原音乐控制器的标识。

[LayerEffectTests](../../Tests/NanoVideo.Export.Tests/LayerEffectTests.cs)在 1920 × 1080、30 fps 下比较原工程与提取关联并重开后的工程。第 0、30、45、90、239、240、719 帧逐像素一致。实际用 CPU 编码分别导出 `[0, 6)`、`[44, 47)`、`[239, 242)`、`[717, 720)` 四个帧区间，核对各文件帧数，并用 FFmpeg 的 `framecrc` 比较解码后的音画，四组均一致。这项对照共抽查每版 15 帧，未逐帧导出整部作品。

[LayerEffectInstanceTests](../../Tests/NanoVideo.Export.Tests/LayerEffectInstanceTests.cs)把效果限制在片段局部第 1 至 3 秒，在起点前、起点、区间内、终点和终点后核对属性帧与直接曲线采样。第 3 秒已恢复原值。重复展开不会添加第二份处理步骤，运行时区间与展开标记不写回工程。重复端口、错误目标和递归引用在写入前被拒绝。

[LayerEffectHistoryTests](../../Tests/NanoVideo.Desktop.Ui.Tests/LayerEffectHistoryTests.cs)先在作品 A 关联，再在 B 放置实例。B 仍引用时撤销创建被拒绝，撤销 B 后可撤销工程操作。依次重做恢复相同标识。另测保留未保存草稿、切换时间线后显式保存、两次撤销重做及同路径外部文件保护。即便重新打开相同工程文件，旧的创建弹窗也不能提交。
