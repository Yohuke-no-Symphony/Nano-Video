using System.Text.Json.Serialization;
using NanoVideo.Core.Assets;

namespace NanoVideo.Core.Scripting;

/// <summary>标识一次资源准备所属的编译版本、组件挂点与预合成实例，不包含会随播放改变的帧值。</summary>
public sealed record ComponentPreparationContext(string Version, Guid ScriptId, Guid InstanceId, Guid ObjectId, string? InstancePath)
{
    [JsonIgnore]
    public AssetReader AssetDatabase { get; internal init; } = AssetReader.Empty;
    public IReadOnlyDictionary<string, Guid> Objects { get; internal init; } = new Dictionary<string, Guid>();
}
