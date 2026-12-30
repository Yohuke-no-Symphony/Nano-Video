namespace NanoVideo.Scripting;

/// <summary>以声明式控件组合组件或字段检查器。仅在授权工作进程执行。</summary>
public interface IInspectorEditor
{
    /// <summary>声明控件和按钮响应。未触发按钮时禁止提交修改。</summary>
    void Build(InspectorContext inspector);
}
