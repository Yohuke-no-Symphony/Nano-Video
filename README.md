# Visual Music

用音频、MIDI 与曲绘制作音乐可视化视频。项目使用 .NET 10、Avalonia 和 SkiaSharp，桌面目标为 Apple 芯片 Mac 和 Windows x64。可用节点图组织数据和图层，也可以在图中加入独立的 C# 计算、C# 二维绘图和 SkSL 光效节点。

## 第一个工程

1. 在欢迎页选择「新建工程」。可选「默认频谱工程」「空白工程」或 [8 套内置模板](Templates/README.md)。想用一条音频快速看到完整画面，可从「霓虹落日」开始。
2. 创建时可直接选择主音轨。也可以稍后在「素材库」导入音频，首条自动成为主音轨，右击其他音频可选「设为主音轨」。其余分轨可独立试听和分析。音频默认链接，其他素材默认复制，导入时可改。
3. 按需导入 MIDI、事件谱或曲绘。选择节点，在「属性」中绑定素材、调整增益和颜色，点击「应用属性」。分轨可在时间线上拖动或输入毫秒偏移。MIDI 依原始速度图和拍号计时。
4. 右击节点图空白处，按类别查找节点。将输出拖到同类型输入，未接线的数值可直接在节点上编辑。也可在「模板与节点组」插入 [8 个独立节点组](NodeGroups/README.md)。[无代码连线示例](docs/visual-programming.md)演示按帧淡入、分支切换和循环复制。
5. 用「画面 → 场景与镜头」编辑场景、章节、镜头和锚点。保存工程，选择「文件 → 导出视频」。成片只使用主音轨，支持 H.264 或 HEVC。移交工程之前使用「文件 → 收集项目素材」并复制整个工程目录。

**编写脚本**　选中「素材库 → 脚本」或其子目录，点击「新建脚本」并选择「C# 计算」「C# 绘制」或「SkSL 光效」。新脚本会在编辑器中打开，可以先保存备用。右击脚本选择「添加到节点图」即可创建实例，移除实例会保留脚本。使用「代码 → 生成脚本工程…」可在 Rider 中开发，详见[脚本复用和 IDE 同步](docs/script-projects.md)。

**脚本权限**　打开陌生工程时，先用安全模式检查源码。信任可以仅限本次会话，也可按工程路径在本机记住。后者包括外部编辑器写入的代码，可在「代码」菜单撤销。工作进程可以读写当前用户的文件，超时保护无法替代系统沙箱。

## 工程与工作台

一个工程可产出多条视频。在时间线面板复制当前时间轴，打开「画面 → 时间轴设置与选段」，修改尺寸、帧率和入出点。选择「原片截取」保留原曲动画进度，或用「独立短版」从零开始动画。用子图复用不同版本的画面效果。详见[多时间轴与子图](docs/timelines.md)。

`.vmusic` 登记工程素材与文件引用。`Assets/` 下有「视觉」「脚本」「音频」「图」「时间轴」五个根目录，均支持多层目录。工作台整理工程内文件时会调整磁盘路径，链接的外部文件保留原位置。移交工程时请收集素材并复制整个工程目录。`backup/` 保存备份，`caches/` 可在关闭工程后重建。欢迎页可搜索、置顶和移除最近项。

菜单和标题栏共用窗口顶部。拖动面板标题可调整停靠位置。「视图」可找回或浮动面板，「布局」提供创作、编程、预览和个人方案。个人布局与音乐工程分开保存。详见[工作台](docs/workbench.md)。

## 构建、运行和测试

使用 [global.json](global.json) 指定的 .NET 10.0.4xx SDK。在仓库根目录执行以下命令。首次还原需要 NuGet 或本地包缓存，媒体功能和相关测试需要 FFmpeg、ffprobe 和 ffplay。可执行文件查找规则见[媒体工具](docs/media.md)。

```sh
dotnet restore VisualMusic.sln
dotnet build VisualMusic.sln -c Release --no-restore
dotnet test VisualMusic.sln -c Release --no-build
dotnet run --project src/VisualMusic.Desktop -c Release --no-build
```

也可用 Rider 打开 [VisualMusic.sln](VisualMusic.sln) 并启动 `VisualMusic.Desktop`，或用 PowerShell 7 运行 `pwsh -NoProfile -File scripts/build.ps1` 构建并测试。自包含包的构建步骤见[发布](docs/publishing.md)。本机验证和待验收平台见[验收记录](docs/validation/README.md)。

## 从命令行打开或导出

```sh
VisualMusic.Desktop "工程/画面.vmusic"
VisualMusic.Desktop --export "工程/画面.vmusic" "成片.mp4"
VisualMusic.Desktop --export "工程/Assets/Timelines/竖屏版.vmtimeline" "竖屏版.mp4"
VisualMusic.Desktop --measure-preview "工程/画面.vmusic"
```

CLI 拒绝覆盖已有文件。只有在审阅并信任工程代码后才可给导出命令追加 `--trust-code`。性能采样窗口会在完成后退出。桌面预览使用可用的 Skia 后端，离屏导出采用 CPU 光栅化，硬件编码与渲染分别配置。

## 开发资料

- [模块与引用](docs/architecture.md) · [模板与节点组](docs/library.md) · [MP4 导出](docs/export.md)
- [分轨和 MIDI](docs/tracks.md) · [C# 节点](docs/scripting.md) · [绘图命令](docs/drawing.md) · [SkSL](docs/rendering.md)
- [环形频谱与横条谱](docs/march-effects.md) · [弧形光轨舞台](docs/suite-effects.md)

个人工程和本地参考素材放入已忽略的 `LocalProjects/`、`References/`。打包和验证产物放入 `artifacts/`。请勿提交参考音乐、谱面、曲绘或本机路径。
