using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed class RigMappingRow : ObservableObject
{
    public RigMappingRow(RigChoice from, RigChoice[] choices, Guid previous)
    {
        From = from;
        Choices = [new(Guid.Empty, UiLanguage.Get("Rig.Unassigned")), .. choices];
        var prior = choices.FirstOrDefault(c => c.Id == previous);
        var matches = choices.Where(c => c.Label == from.Label).ToArray();
        Selected = prior ?? choices.FirstOrDefault(c => c.Id == from.Id) ??
            (matches.Length == 1 ? matches[0] : Choices[0]);
    }

    public RigChoice From { get; }
    public RigChoice[] Choices { get; }
    public RigChoice Selected
    {
        get;
        set
        {
            if (value is not null)
            {
                SetProperty(ref field, value);
            }
        }
    }
}
