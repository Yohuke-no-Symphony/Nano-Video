namespace NanoVideo.Scripting;

/// <summary>组件 Guid 输入可以引用的对象。Any 兼容旧工程的轨道、片段、媒体和工程资源。</summary>
public enum ComponentObjectKind
{
    Any,
    Track,
    Clip,
    Image,
    Video,
    Texture,
    Audio,
    Midi,
    Material,
    TextStyle,
    Font
}
