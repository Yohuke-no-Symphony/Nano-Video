using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

/// <summary>A frame-local drawing surface and read-only project snapshot. Set Duration on each draw to show the playback bar.</summary>
public sealed class InspectorPreviewContext
{
    private readonly List<EditorDrawing> drawing = [];
    private readonly InspectorPreviewRequest request;
    private double? seek;
    private bool? playing;

    internal InspectorPreviewContext(InspectorPreviewRequest request, AssetReader assets)
    {
        this.request = request;
        AssetDatabase = assets;
        Canvas = new(drawing, request.Event, request.Height);
    }

    public Guid AssetId => request.AssetId;
    public AssetReader AssetDatabase { get; }
    public EditorCanvas Canvas { get; }
    public double Width => request.Width;
    public double Height => request.Height;
    public double Zoom => request.Zoom;
    public FrameRate FrameRate => request.FrameRate;
    public double Duration { get; set; }
    public double Position => seek ?? request.Position;
    public bool IsPlaying => playing ?? request.IsPlaying;

    /// <summary>Reads the selected asset from the current snapshot.</summary>
    public T? Load<T>() where T : class => AssetDatabase.LoadAsset<T>(AssetId);

    /// <summary>Requests a change to the local playhead, in seconds.</summary>
    public void Seek(double seconds) => seek = seconds;

    /// <summary>Starts local playback.</summary>
    public void Play() => playing = true;

    /// <summary>Pauses local playback.</summary>
    public void Pause() => playing = false;

    internal InspectorPreviewFrame Result() => new(request.InstanceId, AssetId, Duration, drawing, seek, playing);
}
