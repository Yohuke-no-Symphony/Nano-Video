# Data assets, importers and editor menus

[简体中文](asset-scripts.zh-CN.md)

Use a `.nvasset` file for shared configuration. Put data types in a runtime script folder. Put importer and menu code in `Assets/Editor` or an editor-only assembly. The compiler discovers declarations without evaluating project code. Custom importers, command validators, commands and interactive inspectors run in the script worker after you trust the project. Only grant this to code you reviewed.

## Create a reusable palette

Save this type as `Assets/Palette.cs`.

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

Save its list element as `Assets/Swatch.cs`.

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

Refresh assets, then choose **Create → Graphics → Palette** in the Project panel. Select the file to edit its fields. The built-in **Event score** entry creates an editable `EventScoreAsset` with time in seconds, MIDI pitch and normalized velocity. Select a note to change its values, insert another note or delete it. Extract a generated child into an independent asset before editing it.

- Keep `Id` stable when renaming the type. Omitting it uses the fully qualified class name. Omitting `CreateAssetMenu` keeps a concrete data type available to code without a creation entry. Each concrete class needs a public parameterless constructor.
- Use public properties with public getters and setters. The first `Input` argument is the stored key. Keep it when renaming C# properties. Inspector creation and reset use the attribute defaults. Match C# initializers to those defaults when constructing data in code.
- Supported values include `double`, `float`, `int`, `bool`, `string`, named enum values, ARGB `uint`, `Vector2`, `Vector3`, `Guid`, `AssetRef<T>`, nested serializable types, one-dimensional arrays and `List<T>`. Use `palette.Parent.Load(database)` to resolve a typed reference. Handle a missing asset before using the result.
- `Icon` takes a built-in icon name or a project image such as `Assets/Palette.png`. An instance can override it with a name, image path or image GUID. Clear the override to inherit the type icon.
- The document preserves `TypeId`, `Data` and the optional `Icon` if the type is missing. Restore the script and refresh to resume editing. The [Inspector API](inspector-api.md) accepts `[CustomEditor(typeof(Palette))]` and `[PropertyDrawer(typeof(Swatch), nameof(Swatch.Weight))]`. Use the [AXAML view rules](editor-windows.md) for custom field layouts.

## Import a custom extension

Save `Assets/Editor/PaletteImporter.cs`. Add a UTF-8 file named `Assets/Spring.palette` containing one title. Refresh and select the source to edit the importer prefix.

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

Register each extension once. Increase the importer version when the output format changes. A fresh instance receives saved settings for each import. Read the source snapshot with `Source`, `OpenRead()` or `ReadAllText()`. Declare inputs with `DependsOnSourceAsset(path)` or `DependsOnSourceAsset(id)` before reading other assets from `context.AssetDatabase`. Changes to those dependencies invalidate the cached result.

Keep output keys unique and stable. Changing a display name preserves references. Changing a key gives the child a new identity. Use `AddMedia(key, extension, bytes, name)` for complete image, audio, video or MIDI files. Use `AddObjectToAsset` for data, including an `EventScoreAsset`. Call `SetMainObject` once on an existing key. For a companion importer on a built-in format, set `Preprocess = true` to keep the original as main when no main key is supplied. MIDI also provides `BuiltInScore` and reserves the output key `score`.

Report progress from 0 to 1. `LogImportWarning` records a diagnostic. `LogImportError` or a thrown exception fails the import. Use [AssetReader](asset-database.md) methods `GetMainAssetAtPath(path)`, `GetSubAssets(id)` and `LoadAllAssetsAtPath(path)` to locate outputs.

## Register a command

Save `Assets/Editor/PaletteMenus.cs`.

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

Paths like `Tools/Palettes/Inspect` create main menu groups. `Assets/` entries also appear in the Project context menu, `Assets/Create/` in Create and `CONTEXT/Type/Action` in the matching Inspector menu. Use a short or fully qualified type name. A lower priority appears first. A gap greater than ten starts a group. Use `Primary+` for the platform shortcut modifier. Existing workbench shortcuts take priority. Context-only entries have no global shortcut.

Use a synchronous static method with no arguments or one `MenuCommand`. An action returns `void` or an `EditorChangeSet`. The optional validator on the same path returns `bool` and should have no side effects. Validation can run repeatedly and runs again before executing the action. `Context` identifies a clicked target when present. Read `Selection` and `Snapshot` for the wider selection. `Changes`, `CreateAsset` and `SaveAsset` propose edits for review. The host checks the project revision again before applying them. The previous successful menu stays available while a replacement build has errors.

## Refresh and cache

Refresh displays indexing progress in workbenches for the same project. Editing pauses while updating the index. Media processing can continue in the background. Script compilation has its own indicator. Keep the source file and its `.meta` settings together when moving files. Preview proxies do not affect export. Sampling, transparent edge, channel and resampling choices also apply to final output. See [media](media.md).

A child retains its identity through the parent GUID and the importer's local key. Keep keys stable. Reuse depends on the importer version, script build, input content, settings and declared dependencies. The project stores receipts under `Caches/Imported/` and content-addressed outputs under `Caches/Imported/Objects/`. The reserved `Assets/.nvimport-*` names in manifests and packages are logical paths. Resolve these names through `AssetDisk.Resolve`. Reimport the parent to regenerate those files. A failed import retains the previous result and reports details in Console. Current exports check the outputs they use. Historical versions read their frozen outputs.
