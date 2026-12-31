using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed class RigMappingViewModel : ObservableObject
{
    public RigMappingViewModel(RigAsset origin, RigAsset target, IEnumerable<string> channels,
        IReadOnlyDictionary<Guid, Guid> current)
    {
        HashSet<Guid> used = [];
        foreach (var property in channels)
        {
            if (!RigChannels.IsChannel(property))
            {
                throw RigBinding.Invalid(property);
            }
            used.Add(RigChannels.Id(property));
        }
        List<RigMappingRow> rows = [];
        void Add(string title, IEnumerable<RigChoice> source, RigChoice[] options)
        {
            string Label(string name) => UiLanguage.Get(title) + " · " + name;
            var choices = options.Select(c => c with { Label = Label(c.Label) }).ToArray();
            foreach (var item in source.Where(c => used.Remove(c.Id)))
            {
                var row = new RigMappingRow(item with { Label = Label(item.Label) }, choices, current.GetValueOrDefault(item.Id));
                row.PropertyChanged += (_, _) => OnPropertyChanged(nameof(CanApply));
                rows.Add(row);
            }
        }
        Add("Rig.Bone", origin.Bones.Select(b => new RigChoice(b.Id, b.Name)),
            target.Bones.Select(b => new RigChoice(b.Id, b.Name)).ToArray());
        Add("Rig.Constraints", origin.Constraints.Select(c => new RigChoice(c.Id, c.Name)),
            target.Constraints.Select(c => new RigChoice(c.Id, c.Name)).ToArray());
        Add("Rig.Slots", origin.Slots.Select(s => new RigChoice(s.Id, s.Name)),
            target.Slots.Select(s => new RigChoice(s.Id, s.Name)).ToArray());
        if (used.Count > 0)
        {
            throw new InvalidDataException(UiLanguage.Format("Rig.MissingMap", string.Join(", ", used)));
        }
        Rows = [.. rows];
    }

    public RigMappingRow[] Rows { get; }
    public bool CanApply => Rows.All(r => r.Selected.Id != Guid.Empty) &&
        Rows.Select(r => r.Selected.Id).Distinct().Count() == Rows.Length;

    public Dictionary<Guid, Guid> Commit(IReadOnlyDictionary<Guid, Guid> previous)
    {
        if (!CanApply)
        {
            throw new InvalidOperationException(UiLanguage.Get("Rig.MapConflict"));
        }
        var result = new Dictionary<Guid, Guid>(previous);
        foreach (var row in Rows)
        {
            result[row.From.Id] = row.Selected.Id;
        }
        return result;
    }
}
