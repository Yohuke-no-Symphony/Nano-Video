namespace NanoVideo.Pipeline;

/// <summary>一个输入在当前作品内的具体使用位置。共享图端口由实例标识区分。</summary>
public sealed record MusicReplacementInput(Guid OwnerId, Guid BindingId, string Label, MusicInputRoute Route,
    Guid? ControllerId = null);
