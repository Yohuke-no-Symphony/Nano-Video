using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class DriverEditorViewModel : ObservableObject
{
    private readonly DriverOperation[] operations = Enum.GetValues<DriverOperation>();

    public DriverEditorViewModel(PropertyDriver original)
    {
        operationIndex = Array.IndexOf(operations, original.Operation);
        Operations = operations.Select(operation => UiLanguage.Get("Driver" + operation)).ToArray();
        mapping = original.Mapping is not null;
    }

    public string[] Operations { get; }
    public DriverOperation Operation => operations[OperationIndex];
    public bool Clamp => Operation == DriverOperation.Clamp;
    public bool Blend => Operation == DriverOperation.Blend;
    public bool HasAmount => !Clamp && Source?.Constant == true;
    public bool HasChannels => !Clamp && Source?.Channels > 1;
    public bool HasMapping => !Clamp && Mapping;
    public bool HasEnvelope => HasMapping && Source?.IsMusic == true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Clamp), nameof(Blend), nameof(HasAmount), nameof(HasChannels),
        nameof(HasMapping), nameof(HasEnvelope))]
    private int operationIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAmount), nameof(HasChannels), nameof(HasEnvelope))]
    private DriverSource? source;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMapping), nameof(HasEnvelope))]
    private bool mapping;
}
