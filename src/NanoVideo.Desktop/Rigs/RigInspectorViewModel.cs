using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Rigs;

internal sealed class RigInspectorViewModel(RigInstance instance, bool autoKey, Action<bool> changeKey,
    Action<bool> loop, string[] labels, int active, Action<int> showChannel)
{
    public string[] ChannelLabels { get; } = labels;

    public int ChannelIndex
    {
        get => active;
        set
        {
            if ((uint)value < ChannelLabels.Length && active != value)
            {
                active = value;
                showChannel(value);
            }
        }
    }

    public bool Loop
    {
        get => instance.Loop;
        set
        {
            if (value != Loop)
            {
                loop(value);
            }
        }
    }

    public bool AutoKey
    {
        get => autoKey;
        set
        {
            autoKey = value;
            changeKey(value);
        }
    }
}
