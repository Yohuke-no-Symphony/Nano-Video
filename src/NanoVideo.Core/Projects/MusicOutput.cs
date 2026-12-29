namespace NanoVideo.Core.Projects;

/// <summary>名称作为 PropertyDriver.Output 保存。MIDI 音高为 0–127，通道为 1–16，力度为 0–1。</summary>
public enum MusicOutput
{
    Energy,
    Peak,
    Rms,
    BandPeak,
    BandRms,
    Beat,
    BeatPhase,
    Pulse,
    Bpm,
    MidiGate,
    MidiPitch,
    MidiVelocity,
    MidiChannel,
    MidiBar,
    MidiBeat,
    MidiNumerator,
    MidiDenominator
}
