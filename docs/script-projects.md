# 在工作台和 IDE 之间编辑脚本

一份脚本可以供多个节点使用。源码、端口和目录保存在 `.vmusic` 中，节点各自保留连线、位置与参数。只在工作台编辑和运行脚本时，无需安装 .NET SDK。

## 做一个随频谱起伏的光晕

1. 在「素材库」选中「脚本」或其子目录，点击「新建脚本 → C# 绘制」。工作台会打开代码编辑器。此时脚本已加入素材库，节点图保持原样。
2. 用下方代码替换编辑器中的全部内容，点击「应用」或按 Ctrl / ⌘ + Enter。
3. 右击脚本，选择「添加到节点图」。把「音频输入」接到「双窗频谱」，将「双窗频谱」的「数据」连到脚本的「频谱」，再把脚本的「光晕」连到「画面输出」。若要保留原画面，用「图层合成」把原画面接到底层、光晕接到前景。
4. 确认代码可信后，选择「代码 → 允许本次运行…」。导入音频并设为主音轨，拖动时间线观察光晕。频谱未连接时也能看到一个小光点。

```csharp
[Input("series", "频谱")]
public float[] Spectrum { get; set; } = [];

[Output("layer", "光晕")]
public DrawCommand[] Layer { get; set; } = [];

public void Evaluate(FrameContext frame)
{
    var scene = frame.Scene;
    var x = frame.CanvasWidth * scene.AnchorX;
    var y = frame.CanvasHeight * scene.AnchorY;
    var peak = Spectrum.Length == 0 ? 0f : Math.Clamp(Spectrum.Max(), 0f, 1f);
    var radius = Math.Min(frame.CanvasWidth, frame.CanvasHeight) * (0.05f + 0.2f * peak);
    var tint = scene.Variant == 1 ? 0xFFFFB860u : 0xFF73D8C1u;
    Layer =
    [
        new DrawCommand(x - radius, y - radius, 2 * radius, 2 * radius, 0xFFFFFFFF)
        {
            Shape = ShapeKind.Ellipse,
            Gradient = new RadialGradient([tint, tint & 0x00FFFFFFu], [0f, 1f]),
            Additive = true
        }
    ];
}
```

在「画面 → 场景与镜头」调整锚点。把场景的变体编号设为 `1`，光晕会切换为暖色。更多端口类型、场景时间和渐变规则见[脚本接口](scripting.md)。

## 复用和交换

- 在节点图打开「节点库 → 工程脚本」，选择同一脚本即可再插入一个实例。双击素材库中的脚本，或选中实例后使用「代码 → 编辑所选节点」。应用修改会更新所有引用它的节点。保留端口 ID 可维持连线，删除端口或更改类型后请检查受影响的连线。
- 删除节点会保留脚本。要移除脚本，先移除所有引用它的节点。已经导出的文件会保留。
- 要独立修改其中一份，右击脚本选择「导出脚本…」，再选中目标目录使用「代码 → 导入脚本…」。每次导入都会创建独立资源，名称取自文件名。它与原文件没有持续同步关系。
- C# 使用 `.cs`，SkSL 使用 `.sksl`。导出的 C# 文件包含完整类。导入也接受单个脚本类、工作台成员声明或旧版方法体。交换旧版绘制脚本时，建议用工作台导出的完整文件保留类型信息。

## 在 Rider 或其他 IDE 编辑

1. 应用编辑器中的改动，选择「代码 → 在 IDE 中打开脚本工程」。工作台先保存工程，再调用系统关联的程序。也可使用「生成脚本工程…」查看路径，自行打开 `VisualMusic.Scripts.csproj`。
2. 在 IDE 编辑已有的 `.cs` 类成员或 `.sksl` 文件，保存。保留生成的命名空间、类和文件名。IDE 项目树通过 `Link` 显示脚本目录与名称，磁盘文件名按脚本 ID 保持稳定。
3. 切回工作台时，只要本次已生成或同步过工程、编辑器没有未应用的草稿且没有同步正在进行，工作台会尝试读取外部改动。也可选择「代码 → 从 IDE 同步脚本」。重新打开工程后，先手动同步一次即可恢复自动读取。
4. 检查更新后的端口和所有引用节点，保存 `.vmusic`。本次会话中，工作台保存时也会将已应用的脚本和目录变更写回已关联的 IDE 工程。新的 C# 或自定义 SkSL 源码需要检查并授权后才能运行。

每个工程在同级的 `Scripts-<标识>` 目录下生成独立的 .NET 10 类库。工作台把当前版本的 `VisualMusic.Core.dll` 和 `VisualMusic.Scripting.dll` 放入 `lib/`。IDE 构建需要 .NET 10 SDK。`.sksl` 以 `None` 项列出，由工作台检查。端口规则和脚本运行结果也要回到工作台验证。

**同步只处理工程中已有的脚本。** 在 IDE 新建的文件需要通过「导入脚本…」加入工程。额外的包引用、辅助文件和类外的 `using` 指令不会随源码导入。工作台从源码重新编译脚本，IDE 的构建产物无需复制。

## 冲突和恢复

工作台用 `.visualmusic-sync.json` 记录上次同步时的工程源码和外部文件摘要。请保留这份记录。自动读取报错后会暂停，解决问题后手动同步即可重试。

| 提示或现象 | 处理方法 |
| --- | --- |
| 外部源码已修改 | 先「从 IDE 同步脚本」，检查结果后再保存工程。 |
| 两边都改了同一脚本 | 先把两份源码分别备份到工作区外。手工合并后让两边的脚本内容一致，应用并手动同步。 |
| 编辑器有草稿或源码报错 | 先处理草稿，再根据诊断修正外部文件，保存并重试。 |
| 脚本文件丢失、工程文件被手改或同步记录损坏 | 先备份整个脚本目录。可将旧目录移到别处，从已保存的 `.vmusic` 重新生成，再对照备份合并剩余修改。 |

## 从命令行生成

发布版可直接执行下面的命令。第一条输出生成的工程绝对路径，第二条中的路径请换成该输出。

```sh
VisualMusic.Desktop --script-project "工程/画面.vmusic"
dotnet build "工程/Scripts-<标识>/VisualMusic.Scripts.csproj" -c Release
```

从源码运行时，在仓库根目录执行 `dotnet run --project src/VisualMusic.Desktop -c Release -- --script-project "工程/画面.vmusic"`。该命令读取已保存的工程并生成工作区。需要把 IDE 改动写回 `.vmusic` 时，在工作台同步并保存。

命令行导出包含 C# 或自定义 SkSL 的视频时，只在确认代码可信后给 `--export` 命令追加 `--trust-code`。详情见[导出说明](export.md)。
