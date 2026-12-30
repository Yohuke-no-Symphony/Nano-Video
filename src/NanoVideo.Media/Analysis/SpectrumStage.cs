namespace NanoVideo.Media;

/// <summary>Stages of full-track dual-window analysis from cache lookup to publication.</summary>
public enum SpectrumStage
{
    CheckingCache,
    Waiting,
    Decoding,
    Transforming,
    Normalizing,
    Saving
}
