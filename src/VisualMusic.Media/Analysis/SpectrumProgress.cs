namespace VisualMusic.Media;

/// <summary>双窗频谱进度。只有变换阶段按实际完成的帧计数。</summary>
public readonly record struct SpectrumProgress(SpectrumStage Stage, int CompletedFrames = 0, int TotalFrames = 0);
