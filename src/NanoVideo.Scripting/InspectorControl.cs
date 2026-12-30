namespace NanoVideo.Scripting;

/// <summary>宿主绘制的字段或操作。字段引用使用声明 ID，控件的显示名称可以不同。</summary>
public sealed record InspectorControl(string Key, string? Label = null, string? Group = null,
    bool ReadOnly = false, bool IsButton = false, string? HorizontalGroup = null);
