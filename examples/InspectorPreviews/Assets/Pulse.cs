using NanoVideo.Core.Assets;
using NanoVideo.Scripting;

[CreateAssetMenu("Examples/Pulse", Id = "example.pulse")]
public sealed class Pulse : DataAsset
{
    [Input("seconds", "Duration", 4)]
    public double Seconds { get; set; } = 4;
}
