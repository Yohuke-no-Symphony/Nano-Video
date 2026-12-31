# 数据资产、导入器与编辑器菜单

[English](asset-scripts.md)

用 `.nvasset` 保存可复用的配置。数据类型放在运行时脚本目录，导入器和菜单放在 `Assets/Editor` 或仅编辑器程序集。编译器通过声明发现类型，读取声明时不会执行工程代码。授信后，脚本工作进程才能执行自定义导入器、菜单校验、命令和交互式检查器。请只信任已核对的代码。

## 创建可复用的调色板

把下列类型保存到 `Assets/Palette.cs`。

```csharp
using System;
using System.Collections.Generic;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Scripting;

[CreateAssetMenu("Graphics/Palette", Id = "demo.palette", FileName = "Palette", Icon = "Image", Order = 20)]
public sealed class Palette : DataAsset
{
    [Input("title", "Title", "Default")] public string Title { get; set; } = "Default";
    [Input("enabled", "Enabled", true)] public bool Enabled { get; set; } = true;
    [Input("offset", "Offset", 0, 0)] public Vector2 Offset { get; set; }
    [Input("parent", "Parent")] public AssetRef<Palette> Parent { get; set; }
    [Input("colors", "Colors")] public List<Swatch> Colors { get; set; } = [];
}
```

把列表元素类型保存到 `Assets/Swatch.cs`。

```csharp
using System;
using NanoVideo.Scripting;

[Serializable]
public sealed class Swatch
{
    [Input("color", "Color")] public uint Color { get; set; }
    [Input("weight", "Weight", 1)] public double Weight { get; set; } = 1;
}
```

刷新素材后，在项目面板选择 **创建 → Graphics → Palette**，选中文件即可编辑字段。内置的 **事件谱** 会创建可编辑的 `EventScoreAsset`，时间单位为秒，使用 MIDI 音高和归一化力度。选中音符可修改参数、插入或删除音符。需要修改导入生成的子资产时，先提取为独立资产。

- 重命名类型时保持 `Id` 不变。省略它时采用完整类名。具体数据类型即使没有 `CreateAssetMenu` 也可供代码使用，只是没有创建入口。具体类需要公开无参构造函数。
- 使用有公开 getter 和 setter 的属性。`Input` 的第一个参数是存储键，重命名 C# 属性时应保留。检查器创建和重置时使用特性默认值。代码中自行构造数据时，建议初始化为相同的值。
- 可使用 `double`、`float`、`int`、`bool`、`string`、具名枚举值、ARGB `uint`、`Vector2`、`Vector3`、`Guid`、`AssetRef<T>`、可序列化的嵌套类型、一维数组和 `List<T>`。用 `palette.Parent.Load(database)` 解析类型化引用，使用结果前先处理资产缺失。
- `Icon` 可指定内置图标名或工程内图片路径，例如 `Assets/Palette.png`。单个实例还可通过名称、图片路径或图片 GUID 覆盖图标，清空后恢复类型图标。
- 类型缺失时，文档保留 `TypeId`、`Data` 和可选的 `Icon`。恢复脚本并刷新即可继续编辑。[检查器 API](inspector-api.zh-CN.md) 支持 `[CustomEditor(typeof(Palette))]` 和 `[PropertyDrawer(typeof(Swatch), nameof(Swatch.Weight))]`。自定义字段布局遵循 [AXAML 视图规则](editor-windows.zh-CN.md)。

## 导入自定义后缀

保存 `Assets/Editor/PaletteImporter.cs`，再添加一个只含一行标题的 UTF-8 文件 `Assets/Spring.palette`。刷新后选择源文件即可修改导入器的前缀。

```csharp
using NanoVideo.Scripting;

[ScriptedImporter(1, "palette", Id = "demo.palette-import")]
public sealed class PaletteImporter : ScriptedImporter
{
    [Input("prefix", "Prefix", "Theme ")] public string Prefix { get; set; } = "Theme ";

    public override void OnImportAsset(AssetImportContext context)
    {
        var title = Prefix + context.ReadAllText().Trim();
        context.ReportProgress(0.5, context.AssetPath);
        context.AddObjectToAsset("palette", new Palette { Title = title }, title);
        context.AddObjectToAsset("fallback", new Palette(), "Fallback");
        context.SetMainObject("palette");
    }
}
```

同一后缀只注册一次。输出格式改变时递增导入器版本。每次导入都会创建新实例并载入该源文件保存的设置。使用 `Source`、`OpenRead()` 或 `ReadAllText()` 读取源快照。通过 `context.AssetDatabase` 读取其他资产前，用 `DependsOnSourceAsset(path)` 或 `DependsOnSourceAsset(id)` 声明输入。依赖变化会使缓存失效。

输出键必须唯一且稳定。修改显示名可以保留引用，修改键会产生新标识。用 `AddMedia(key, extension, bytes, name)` 提供完整的图片、音频、视频或 MIDI 文件。用 `AddObjectToAsset` 输出数据资产，包括 `EventScoreAsset`。对已添加的键调用一次 `SetMainObject`。为内置格式添加配套导入器时，可以设置 `Preprocess = true`，省略主键时仍以原资产为主。处理 MIDI 时还能读取 `BuiltInScore`，此时输出键 `score` 已由内置事件谱占用。

用 0 到 1 的数值报告进度。`LogImportWarning` 记录警告，`LogImportError` 或抛出异常会让本次导入失败。可通过 [AssetReader](asset-database.zh-CN.md) 的 `GetMainAssetAtPath(path)`、`GetSubAssets(id)` 和 `LoadAllAssetsAtPath(path)` 查询结果。

## 注册菜单命令

保存 `Assets/Editor/PaletteMenus.cs`。

```csharp
using NanoVideo.Scripting;

public static class PaletteMenus
{
    [MenuItem("Assets/Create/Default Palette", priority: 100, Shortcut = "Primary+Shift+F10")]
    private static void Create(MenuCommand command)
    {
        command.CreateAsset("Assets/Default.nvasset", new Palette());
    }

    [MenuItem("Assets/Create/Default Palette", true)]
    private static bool CanCreate(MenuCommand command)
    {
        return !command.AssetDatabase.AssetPathExists("Assets/Default.nvasset");
    }

    [MenuItem("CONTEXT/Palette/Enable")]
    private static void Enable(MenuCommand command)
    {
        if (command.Context is { } id && command.AssetDatabase.LoadAsset<Palette>(id) is { } palette)
        {
            palette.Enabled = true;
            command.SaveAsset(id, palette);
        }
    }
}
```

`Tools/Palettes/Inspect` 这样的路径会生成主菜单分组。`Assets/` 还会出现在项目右键菜单，`Assets/Create/` 加入创建菜单，`CONTEXT/类型/操作` 加入对应检查器菜单。类型可以使用短名或完整名称。优先级数值越小越靠前，相邻优先级相差超过十会分组。`Primary+` 对应当前平台的主修饰键。工作台已有的快捷键优先。仅限上下文的命令没有全局快捷键。

命令使用同步静态方法，接受零个参数或一个 `MenuCommand`，返回 `void` 或 `EditorChangeSet`。可选校验方法使用相同路径，返回 `bool`，应避免副作用。菜单打开时可能多次校验，执行前还会重新校验。存在点击目标时可读取 `Context`，完整选择和工程快照分别由 `Selection` 和 `Snapshot` 提供。用 `Changes`、`CreateAsset` 和 `SaveAsset` 提交待审查的修改，宿主会在应用前再次校验工程版本。如果新版本编译出错，编辑器保留上次成功生成的菜单。

## 刷新和缓存

「刷新」会在同一工程的工作台上显示索引进度。写入索引期间暂停编辑，媒体预处理可转入后台。编译状态独立显示。参数保存在源文件的 `.meta` 中，移动文件时要一起保留。更改预览代理不影响成片，采样、透明边缘、声道和重采样选项会应用到成片。参阅[媒体](media.zh-CN.md)。

子资产按父 GUID 和导入器的局部键确定身份，键应保持稳定。导入器版本、脚本构建、输入内容、参数及声明的依赖共同决定是否复用产物。工程的 `Caches/Imported/` 保存导入记录，`Caches/Imported/Objects/` 保存按内容区分的生成文件。工程清单和资产包保留 `Assets/.nvimport-*` 逻辑路径，通过 `AssetDisk.Resolve` 解析实际文件。请在父资产上重新导入，避免手动修改生成文件。导入失败会保留上一份可用结果，控制台会显示原因。当前导出会检查所需产物，历史版本会读取已冻结的产物。
