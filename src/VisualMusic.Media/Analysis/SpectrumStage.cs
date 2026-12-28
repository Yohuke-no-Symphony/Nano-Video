namespace VisualMusic.Media;

/// <summary>整曲双窗频谱从查找缓存到发布结果的处理阶段。</summary>
public enum SpectrumStage
{
    CheckingCache,
    Waiting,
    Decoding,
    Transforming,
    Normalizing,
    Saving
}
