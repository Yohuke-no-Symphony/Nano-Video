namespace NanoVideo.Media;

/// <summary>Progress for dual-window analysis. Only the transform phase counts actual completed frames.</summary>
public readonly record struct SpectrumProgress(SpectrumStage Stage, int CompletedFrames = 0, int TotalFrames = 0);
