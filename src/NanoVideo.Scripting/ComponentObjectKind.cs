namespace NanoVideo.Scripting;

/// <summary>Objects that a component Guid input can reference. Any supports tracks, clips, media and resources in older projects.</summary>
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
    Font,
    TextClip,
    TextTrack,
    TextTiming,
    AudioSource,
    ImageSource,
    MidiSource
}
