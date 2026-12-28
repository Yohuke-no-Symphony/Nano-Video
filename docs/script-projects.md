# 在工作台和 IDE 之间编辑脚本

工作台和 IDE 共用工程目录 `Assets/Scripts/` 下的源文件。一个脚本能供多个时间轴、子图和节点实例使用。每个实例保留自己的位置、连线和参数。工作台内置 C# 编译器，使用外部 IDE 构建工程时需要 .NET 10 SDK。

## 在内置编辑器中写 C#

在「编辑 → 工程设置 → 常规」中设置新建 C# 脚本的默认命名空间，例如 `MyShow.Scripts`。默认值为 `VisualMusic.ProjectScripts`。工作台同步更新 IDE 工程的 `RootNamespace`，保留已有源文件中的命名空间。新建计算和绘制脚本时，工作台分别从 `ComputeNode` 和 `DrawNode` 开始命名。遇到重名时会追加数字，例如 `ComputeNode2`。

输入 `using System.` 可选择子命名空间。导入命名空间后，可以补全其中的类型和工程内其他文件声明的可见类。按 Ctrl+Space 或 ⌘+Space 可手动触发补全，按 Enter 接受当前项。编辑器根据当前草稿着色，未使用的 `using` 会淡显。引用错误会标在对应名称上，点击底部诊断可跳转到出错的文件和位置。检查与补全在安全模式下也可用。

## 让光晕跟随频谱

1. 在素材库选中「脚本」或子目录，选择「新建脚本 → C# 绘制」。在内置编辑器中用下面的完整类替换文件内容。
2. 停止输入片刻，工作台会保存源码并编译整个工程。看到「检查通过」后，在节点图右键打开「舞台 → 频谱光晕」，或右击素材库脚本并选择「添加到节点图」。
3. 将「音频输入」连接到「双窗频谱」，再将它的序列输出连接到脚本的「频谱」。把「光晕」连到「画面输出」。如果已有背景，用「图层合成」把背景接到底层、光晕接到前景。
4. 确认整个工程的代码可信后，选择「代码 → 允许本次运行…」。导入主音轨并拖动时间线，观察光晕随频谱变大。频谱未连接时会显示小光点。

```csharp
using System;
using System.Linq;
using VisualMusic.Core.Frames;
using VisualMusic.Scripting;

namespace MyShow;

[NodeMenu("舞台/频谱光晕")]
public sealed class Glow
{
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
}
```

在「画面 → 场景与镜头」调整锚点，把变体设为 `1` 会切换到暖色。更多端口、时间和渐变规则见[脚本接口](scripting.md)。

## 组织文件与复用

- `[NodeMenu("舞台/频谱光晕")]` 指定菜单层级。类名、文件名和显示名称可各自命名。每个 C# 文件最多提供一个带标签的节点类。节点类需要公开无参构造、公开实例方法 `void Evaluate(FrameContext frame)` 和至少一个输出。
- 可以在同一工程中定义公共函数、接口、基类、泛型、结构体和枚举。未标记的类只参与编译。要共享计算逻辑，可在 `Assets/Scripts/Shared/` 新建辅助文件，在多个节点中通过命名空间引用。
- 修改脚本会更新引用它的节点。保留端口 ID 可维持连线。移除脚本之前要先移除所有时间轴和子图中对它的引用。
- 右击脚本选择「导出脚本…」可得到独立的 `.cs` 或 `.sksl` 文件。选择目标目录再用「代码 → 导入脚本…」创建工程内的副本。跨工程交换时还需带上用到的辅助文件。若两个副本声明同名类型，请修改命名空间或类名。
- 旧工程首次保存时会备份并把内嵌 C# 片段迁移为完整类。移动工程时请一起复制 `.vmusic` 和 `Assets/`。

## 用 Rider 或其他 IDE 编辑

1. 选择「代码 → 在 IDE 中打开脚本工程」。也可以通过「生成脚本工程…」找到与 `.vmusic` 同目录、同名的 `.csproj`。在偏好设置中指定外部编辑器并启用外部打开后，双击脚本会直接定位到文件。
2. 在 IDE 中编辑 `Assets/Scripts/` 下的 `.cs` 或 `.sksl`，保存后返回工作台。开启资产自动刷新时，工作台会检查文件变化。关闭自动刷新时，使用素材库的刷新按钮或「代码 → 从 IDE 同步脚本」。
3. 新增文件或改变目录后，用「从 IDE 同步脚本」更新 IDE 项目清单，再保存工程。通过素材库移动、重命名脚本更容易保留引用。外部移动时，工作台可用相同且唯一的源码摘要识别原文件。
4. 在工作台检查诊断和端口。IDE 项目显式列出参与编译的文件，引用 `lib/` 下的 `VisualMusic.Core.dll` 和 `VisualMusic.Scripting.dll`。SkSL 作为 `None` 项交给工作台检查。工作台直接编译源码，手动添加到 IDE 工程的 NuGet 依赖不会自动加载。

## 诊断、冲突和信任

| 现象 | 处理方式 |
| --- | --- |
| 编译失败 | 点击编辑器底部诊断定位文件和行列。错误草稿已写入源文件。已获信任且有成功版本时，预览沿用本次会话的上次成功版本。没有可用版本时预览暂停。修复所有文件后再导出。 |
| 工作台和 IDE 都有修改 | 先把两边的源码分别备份到工程外。手工合并并让编辑器与磁盘内容一致，再刷新资产。保存或撤销检测到外部冲突时会停止写入。 |
| 文件缺失 | 将文件恢复到原路径并刷新。辅助文件缺失也会影响整个工程的编译。 |
| IDE 工程被手改 | 先备份 `.csproj` 和同目录的 `.<工程名>.csproj.sync.json`，检查修改。需要重新生成时把两者一起移到工程外，再生成并核对。 |

打开陌生工程时选择「安全模式打开」，先检查所有脚本。选择「信任并打开」仅授权本次会话。「信任并在本机记住」会按工程路径记录，信任范围包括日后经 IDE 或 Git 写入的修改。工作进程可使用当前用户的文件和网络权限。导入外部脚本时请再次检查来源。可用「代码 → 停止并撤销授权」清除授权。

## 命令行

保存工程后执行以下命令，第一条会打印生成的工程绝对路径。

```sh
VisualMusic.Desktop --script-project "工程/画面.vmusic"
dotnet build "工程/画面.csproj" -c Release
```

从源码运行时，在仓库根目录执行 `dotnet run --project src/VisualMusic.Desktop -c Release -- --script-project "工程/画面.vmusic"`。命令行导出包含 C# 或自定义 SkSL 的工程时，确认代码可信后再给 `--export` 追加 `--trust-code`。详情见[导出说明](export.md)。
