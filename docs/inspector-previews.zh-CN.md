# Inspector 预览

[English](inspector-previews.md) · 简体中文

## 选择资产并试播

单击项目面板中的文件，展开检查器底部的「预览」。动态内容共用播放、暂停、时间显示和可拖动的进度条。固定检查器后可独立比较两个资产。折叠预览、隐藏面板或切换选择会停止对应的播放。

拖动预览上沿的分隔线调整高度，双击恢复默认。每个检查器在切换资产或折叠时保留自己的高度。点击预览标题右侧的齿轮，可以切换引用时间轴、选择样图或调整输入参数。这些设置只影响当前预览。

| 资产 | 可用操作 |
| --- | --- |
| 视频、音频、MIDI | 播放画面、波形或音符视图。MIDI 显示音符和进度，不合成乐器声音。 |
| 图片、字体、样式、材质 | 查看图像、排版或材质样例。材质沿用工程的信任设置。 |
| C#、HLSL 和 HLSL 头文件 | 查看带行号的只读源码。错误和警告在属性下方显示，包含可用的行列位置。 |
| JSON、XML、Markdown、TXT、CSV、TSV、YAML | 选中后显示文件开头的文本，长文件截断时会提示。 |
| 角色、状态机、遮罩 | 查看绑定、播放动画层或检查权重。缺少图像时用骨架显示。 |
| 动作和姿势 | 选择或拖入本工程的 `.nvrig`，双击动作后在[动画编辑器](rig-animation.zh-CN.md)继续使用该角色。零时长姿势只显示固定帧。 |
| 时间线 | 按该时间线的范围、帧率和混音播放，保持当前工作台的时间线不变。 |
| 生成器、滤镜、转场、着色器、VFX | 使用临时片段和实际渲染管线。滤镜和转场可选择输入图。转场的两张样例图在第 2 到 3 秒重叠。VFX 重新定位时按模拟时间求值。 |
| 属性图、脚本图、子图 | 调整输入值，查看可独立求值的输出。依赖外部环境时，可选择使用该图的时间线查看实际合成效果。 |

预览角色按工程和动作的 GUID 在本机记忆。优先匹配同类 ID，再匹配唯一同名对象。无法匹配的通道列在提示中，目标保留绑定姿势。只有能唯一反查源通道的手柄才允许写键。试播不会修改动作或目标角色。点击复位恢复源角色。

## 原生扩展

在 `IDesktopExtension.Register` 中调用 `registry.RegisterPreview("Timeline", context => new MyTimelinePreview(context))`。每个检查器都应返回新的 Avalonia 控件。`DesktopPreviewContext.Asset` 是当前资产信息。通过 `await context.AssetDatabase` 获取只读快照。要共用播放条，请将 `InspectorPlaybackBar.DataContext` 绑定到实现 `IInspectorPlayback` 的本地会话。控件隐藏或卸载时释放渲染和音频资源。原生预览优先于脚本预览，未注册的类型沿用内置预览。

## 在工程脚本里自绘预览

把 [Pulse.cs](../Examples/InspectorPreviews/Assets/Pulse.cs) 放到 `Assets/`，把 [PulsePreview.cs](../Examples/InspectorPreviews/Assets/Editor/PulsePreview.cs) 放到 `Assets/Editor/`。检查脚本后再信任工程。从创建菜单选择 **Examples / Pulse**，选中新建的 `.nvasset`，展开 Inspector 底部的预览。点击播放，在画布上用左键拖动定位，或用滚轮逐帧查看。保持画布焦点按空格键继续播放。将 **Duration** 设为零即可查看静态预览。

宿主统一处理鼠标中键拖动平移。点击 **−** 和 **+** 缩放，按 **Home** 或点击适配按钮复位。滚轮事件交给脚本处理。平移和缩放后，宿主会将指针位置换算回画布坐标再传入脚本。

在标注了 `[CustomEditor(typeof(Pulse))]` 的类上实现 `IInspectorPreview`，提供 `void Draw(InspectorPreviewContext preview)`。同一注册类还可实现 `IInspectorEditor` 来定义 [Inspector 表单](inspector-api.zh-CN.md)。只实现预览时，表单沿用默认字段。每个可见预览都单独创建脚本实例和 Worker，表单和固定面板各自独立。

| 成员 | 用法 |
| --- | --- |
| `preview.AssetId`、`preview.Load<T>()` | 获取所选资产的 GUID 和数据。示例使用 `Load<Pulse>()`，也可为 `TextAsset`、`MaterialAsset`、`RigAnimation` 等类型注册预览。 |
| `preview.AssetDatabase` | 从当前快照按 GUID 读取相关资产。用 `Canvas.Image` 绘制图片时传入图片 GUID。 |
| `preview.Canvas` | 绘制线条、矩形、边框、椭圆、文字和图片。横坐标范围为 0–1000，纵坐标、字号和线宽使用逻辑像素。颜色支持 ARGB 或工作台主题资源。 |
| `preview.Width`、`preview.Height`、`preview.Zoom` | 读取视口的逻辑像素宽高和宿主缩放倍数。画布宽度仍为 1000 个单位。 |
| `preview.Canvas.Event` | 读取 `Kind`、`Button`（如 `Left` 或 `Right`）、`X`、`Y`、`Delta`、`Key`、`Modifiers` 和拖入的 `AssetId`。事件包括 `down`、`move`、`drag`、`up`、`cancel`、`wheel`、`key`、`drop`、`focus` 和 `blur`。空事件表示重绘。 |
| `preview.FrameRate` | 读取工程帧率。每帧时长为 `(double)rate.Denominator / rate.Numerator` 秒。 |
| `preview.Duration` | 每次绘制都设置时长，单位为秒。正值显示公共播放条，零隐藏播放条。 |
| `preview.Position`、`preview.IsPlaying` | 读取本预览的播放位置和播放状态。调用 `Seek(seconds)`、`Play()` 和 `Pause()` 控制播放，定位范围从零到总时长。 |

每次调用都应绘制完整画面。播放位置按实际经过的时间推进，绘制较慢时会跳过中间的重绘。可以在实例字段中保留临时交互状态。隐藏预览时暂停并释放 Worker，再次展开同一面板时使用新实例恢复播放位置。切换选择、重载脚本或撤销信任后，旧请求失效。

每个检查器在成功显示首帧后才会记住脚本版本。新版编译失败或首次绘制抛错时，检查器可用上次成功的版本重新读取当前资产。预览区显示简短提示，控制台记录错误。新版成功显示首帧后，提示消失并更新记录。

回退要求资产和来源脚本相同，且本次授权仍然有效。资产缺失或编辑器已移除时不会恢复旧预览。撤销信任会停止播放并清除记录。

预览 API 只接收画布绘制和本地播放操作，没有工程编辑命令。对 Worker 中读取的对象所作的改动仅在本地生效。工程脚本属于受信任的 C# 代码，仍有 Worker 进程的操作系统权限，进程隔离不会限制任意文件读写。需要编辑工程时可参考[编辑器窗口](editor-windows.zh-CN.md)。
