# 设置页和工程默认值

[English](settings.md) · 简体中文

在「编辑」菜单打开偏好设置或工程设置。两边都可按 Ctrl+F 或 ⌘F 搜索，用方向键选择结果，按 Enter 定位。切换页面会保留草稿。应用工程设置会生成一次可撤销的工程编辑，保存工程即可与其他人共享。

| 位置 | 配置及生效范围 |
| --- | --- |
| 偏好设置 → 外观与颜色 | 深色、浅色、跟随系统。两套配色分别编辑。当前配色在本机窗口实时预览，另一套配色有局部预览。支持按组恢复。应用才保存，取消或关闭会撤回预览。 |
| 偏好设置 → 工作台 | 项目面板的单双栏、缩略图大小、时间线吸附和常规、波纹或覆盖编辑模式。 |
| 偏好设置 → 外部工具 | 脚本编辑器、IDE 工程文件、图片、音频及视频的外部编辑器。 |
| 工程设置 → 常规 | 工程名称和新建 C# 脚本的默认命名空间。 |
| 工程设置 → 导入默认值 | 新导入的图片、视频和音频采用对应默认值。已有素材沿用自己的导入设置。 |
| 工程设置 → 时间轴 → 新建剪辑 | 静帧默认 5 秒，转场默认 1 秒，转场仍受相邻短片段的时长约束。已有剪辑保持原时长。 |
| 工程设置 → 脚本与插件 | 查看程序集和库，定位到项目面板。平台筛选、自动引用和类型列表在文件的检查器中调整。 |

工程仍采用 v1。旧工程缺少相关字段时使用内置默认值。主题、IDE 路径和本机插件偏好不会写进工程。

## 添加工程设置页

将下面的类保存到 `Assets/SubtitleSettings.cs`。也可将包含同一个类的托管 DLL 放入 `Assets/`。只对可信工程授权。授权涵盖后续改动和在主进程中执行的编辑器代码。安全模式可浏览库元数据，停用插件页面。

```csharp
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Scripting;

namespace Show;

[ProjectSettings("Subtitles/Layout/Line breaks", Id = "show.subtitles.layout",
    Keywords = new[] { "wrap", "captions" })]
public sealed class SubtitleSettings
{
    [Input("limit", "Characters per line", 20)]
    public int Limit { get; set; } = 20;

    [Input("style", "Text style")]
    public AssetRef<TextStyleAsset> Style { get; set; }
}
```

编译后打开「工程设置 → Subtitles → Layout → Line breaks」。输入 16，选择文字样式，点击「应用」。页面路径决定树的位置，`Id` 和 `Input` 的第一个参数决定存储键。未指定页面 ID 时取完整类型名。显式指定唯一 ID 可让页面重命名和移动后仍能找到原值。使用有公开无参构造函数的公开类，给属性设置初始值。自动表单读取公开可读写的 `[Input]` 属性。插件暂时缺失时，工程保留已保存的值。

- 编辑工具使用 `snapshot.GetSettings<Show.SubtitleSettings>()`，渲染脚本使用 `frame.GetSettings<Show.SubtitleSettings>()`。两边都要引入 `NanoVideo.Scripting`。返回的是本次快照的副本。用 `settings.Style.Load(frame.AssetDatabase)` 解析所选样式。
- 工具将上限复制给新片段时，已有片段保留旧值。渲染脚本逐帧读取时，下一次预览采用新值。已开始的导出保留其设置和所引用资产的快照。
- 本机页面使用 `[Preferences("Subtitles/Tools", Id = "show.local")]`。通过 `DesktopEditorContext.GetPreferences<T>()` 读取，适合保存编辑工具的显示习惯。避免在本机偏好中存放仅对单个工程有效的资产 ID。

## 自定义一个字段或整页

将下面的类保存为 `Assets/Editor/LineLimitEditor.cs`。它只替换字数控件，样式仍用通用资产选择器。去掉特性里的字段键即可接管整页。控件的 `DataContext` 是本次编辑的草稿。直接修改草稿，让窗口负责应用或取消。控件构造时尚未赋值，在绑定、事件或上下文变更时读取它。

```csharp
using Avalonia.Controls;
using NanoVideo.Desktop.Extensions;

namespace Show;

[SettingsEditor(typeof(SubtitleSettings), "limit")]
public sealed class LineLimitEditor : Button
{
    public LineLimitEditor()
    {
        Content = "Use 16 characters";
        Click += (_, _) => ((SubtitleSettings)DataContext!).Limit = 16;
    }
}
```

显式使用 `.asmdef` 时，在控件所属的程序集勾选「启用 Avalonia」，并引用设置类所在的程序集。需要在渲染时读取的设置类放在普通运行时程序集中。完整 AXAML 和编译绑定见[编辑器窗口](editor-windows.zh-CN.md)，二进制依赖和原生库见[工程插件库](plugin-libraries.zh-CN.md)。

## 外部工具

留空启动参数可使用自动识别的 IDE 参数。自定义参数支持 `{project}`、`{directory}`、`{file}`、`{line}`、`{column}`，分别代表解决方案、目录、文件、行和列。双引号可组合含空格的文本。先分隔参数，再替换路径，不经过 shell。系统默认程序使用系统文件关联。额外扩展名可写成 `.json, .csv`。IDE 显示开关只调整辅助文件，编译需要的源文件、AXAML 和依赖仍会同步。重新生成前会提示备份，详见[脚本工程](script-projects.zh-CN.md)。

图片、音频和视频应用可分别留空使用系统默认程序，或指定应用程序路径。在项目面板右击可编辑的源素材，选择「在外部编辑器中打开」。双击仍打开预览。外部保存后按现有自动刷新设置重新读取，关闭自动刷新时请手动刷新。
