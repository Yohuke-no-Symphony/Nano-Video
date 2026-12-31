using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed class RigInspectorViewModel(ProjectDocument document, RigInstance instance, bool autoKey, Action open,
    Action<bool> changeKey, Action<Guid?> pose, Action<Guid?> animation, Action<bool> loop, Action capture, Action extract,
    Action<string> motionCommand, string[] labels, int active, Action<int> showChannel)
{
    private readonly RigChoice[] poses = Choices(document, ".nvpose", instance.PoseId);
    private readonly RigChoice[] motions = Choices(document, ".nvanim", instance.AnimationId);
    public string[] PoseNames => [UiLanguage.Get("ComponentAssetEmpty"), .. poses.Select(r => r.Label)];
    public string[] MotionNames => [UiLanguage.Get("ComponentAssetEmpty"), .. motions.Select(r => r.Label)];
    public RelayCommand Open { get; } = new(open);
    public RelayCommand Capture { get; } = new(capture);
    public RelayCommand Extract { get; } = new(extract);
    public RelayCommand NewController { get; } = new(() => motionCommand("NewRigAnimator"));
    public RelayCommand EditMotion { get; } = new(() => motionCommand("EditMotion"));
    public bool CanEditMotion { get; } = document.Resources.Any(r =>
        !r.Missing && r.Id == instance.AnimationId && RigResources.IsMotion(r));

    public string[] ChannelLabels { get; } = labels;

    private static RigChoice[] Choices(ProjectDocument document, string extension, Guid? selected)
    {
        var options = document.Resources.Where(r => !r.Missing &&
            (extension == ".nvanim" ? RigResources.IsMotion(r) : r.Extension == extension))
            .Select(r => new RigChoice(r.Id, r.Name)).ToList();
        if (selected is { } id && options.All(option => option.Id != id))
        {
            var name = document.Resources.FirstOrDefault(r => r.Id == id)?.Name ?? id.ToString();
            options.Add(new(id, $"{UiLanguage.Get("Missing")} · {name}"));
        }
        return [.. options];
    }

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

    public int PoseIndex
    {
        get => Array.FindIndex(poses, r => r.Id == instance.PoseId) + 1;
        set
        {
            if (value >= 0 && value <= poses.Length && value != PoseIndex)
            {
                pose(poses.ElementAtOrDefault(value - 1)?.Id);
            }
        }
    }

    public int MotionIndex
    {
        get => Array.FindIndex(motions, r => r.Id == instance.AnimationId) + 1;
        set
        {
            if (value >= 0 && value <= motions.Length && value != MotionIndex)
            {
                animation(motions.ElementAtOrDefault(value - 1)?.Id);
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
