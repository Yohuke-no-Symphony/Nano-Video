using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Music;

internal sealed partial class MusicEditorViewModel : ObservableObject, IDisposable
{
    private readonly ProjectFile file;
    private readonly Dictionary<(Guid? Track, Guid? Asset), MusicOrigin> byOrigin;
    private readonly ILookup<Guid, PropertyDriver> references;
    private readonly Stack<MusicEditSnapshot> undo = [];
    private readonly Stack<MusicEditSnapshot> redo = [];
    private readonly double compositionDuration;
    private MusicRow? selected;
    private MusicOrigin? origin;
    private ProjectAsset? asset;
    private string? coalesce;
    private bool refreshing;
    private bool disposed;

    public MusicEditorViewModel(ProjectFile file, Guid? id = null)
    {
        this.file = file;
        var sequence = file.Document.Sequence;
        references = ProjectReferences.ControllerBindings(file.Document).ToLookup(driver => driver.ControllerId!.Value);
        Origins = MusicOrigin.Choices(file.Document);
        byOrigin = Origins.ToDictionary(item => (item.TrackId, item.AssetId));
        compositionDuration = Math.Max(file.Document.Range.End ?? 0,
            sequence.Tracks.SelectMany(track => track.Clips).Select(clip => clip.End).DefaultIfEmpty().Max());
        timer.Tick += Tick;
        Rebuild(new(sequence.Controllers, id, null, 0));
        if (Rows.Length == 0)
        {
            Create();
        }
    }

    public MusicController[] Controllers => Rows.Select(row => row.Value).ToArray();
    public MusicOrigin[] Origins { get; }
    public MusicRow[] Rows { get; private set; } = [];
    public MusicController? Current => selected?.Value;
    public ProjectAsset[] Assets => origin?.Assets ?? [];
    public bool HasSelection => selected is not null;
    public bool CanRemove => selected is { References: 0 };
    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;
    public bool CanSave => !Busy && Rows.All(row => row.Value.IsValid);
    public bool TrackSource => origin?.TrackId != null;
    public bool Manual => origin is { AssetId: null, TrackId: null };
    public bool Midi => asset?.Kind == AssetKind.Midi;
    public bool HasChannels => asset is not null && ProvidesChannels(asset);
    public bool Audio => asset?.Kind is AssetKind.Audio or AssetKind.Video;
    public string RemoveTip => UiLanguage.Get(CanRemove ? "Remove" : "MusicInUse");

    public MusicRow? Selected
    {
        get => selected;
        set
        {
            if (!refreshing && value != null && value != selected && Rows.Contains(value))
            {
                Select(value, null, 0);
            }
        }
    }

    public MusicOrigin? Origin
    {
        get => origin;
        set
        {
            if (refreshing || value == null || value == origin || selected == null)
            {
                return;
            }
            Record();
            selected.Replace(selected.Value with
            {
                AssetId = value.AssetId, TrackId = value.TrackId, Beats = DefaultBeats(value), AssetBeats = [],
                MidiChannel = value.Assets.Any(ProvidesChannels) ? selected.Value.MidiChannel : null
            }, value);
            Select(selected, null, 0);
        }
    }

    public ProjectAsset? Asset
    {
        get => asset;
        set
        {
            if (!refreshing && value != null && value != asset && Assets.Contains(value))
            {
                Select(selected, value.Id, 0);
            }
        }
    }

    public string Name
    {
        get => Current?.Name ?? string.Empty;
        set => Update(nameof(Name), item => item with { Name = value });
    }

    public decimal? LowHz
    {
        get => (decimal?)Current?.LowHz;
        set => Update(nameof(LowHz), item => item with { LowHz = (double)(value ?? -1) });
    }

    public decimal? HighHz
    {
        get => (decimal?)Current?.HighHz;
        set => Update(nameof(HighHz), item => item with { HighHz = (double)(value ?? 0) });
    }

    public decimal? PulseMs
    {
        get => (decimal?)Current?.PulseSeconds * 1000;
        set => Update(nameof(PulseMs), item => item with { PulseSeconds = (double)(value ?? 0) / 1000 });
    }

    public string[] Channels { get; } = NumberChoices(1, 16);
    public string[] Pitches { get; } = NumberChoices(0, 128);
    public string[] Tracks { get; private set; } = [];

    public int ChannelIndex
    {
        get => HasChannels ? Current?.MidiChannel ?? 0 : 0;
        set
        {
            if (HasChannels && value >= 0)
            {
                Update(nameof(ChannelIndex), item => item with { MidiChannel = value > 0 ? value : null });
            }
        }
    }

    public int PitchIndex
    {
        get => Current?.Pitch + 1 ?? 0;
        set => Update(nameof(PitchIndex), item => item with { Pitch = value > 0 ? value - 1 : null });
    }

    public int TrackIndex
    {
        // 曲目载入前 ComboBox 没有任何选项。此时提供 0 会被控件重置为 -1，载入后也不再选中“全部”。
        get => Tracks.Length == 0 ? -1 : Current?.MidiTrack + 1 ?? 0;
        set
        {
            if (value >= 0)
            {
                Update(nameof(TrackIndex), item => item with { MidiTrack = value > 0 ? value - 1 : null });
            }
        }
    }

    private static bool ProvidesChannels(ProjectAsset item) => item.Kind == AssetKind.Midi &&
        !Path.GetExtension(item.Path).Equals(".json", StringComparison.OrdinalIgnoreCase);

    private static string[] NumberChoices(int start, int count) =>
        [UiLanguage.Get("MusicAll"), .. Enumerable.Range(start, count).Select(i => i.ToString())];

    [RelayCommand]
    public void Create()
    {
        var index = Rows.Length + 1;
        string name;
        do
        {
            name = UiLanguage.Format("MusicDefaultName", index++);
        } while (Rows.Any(row => row.Name == name));
        var source = Origins.FirstOrDefault(choice => choice.Assets.FirstOrDefault()?.Kind == AssetKind.Audio)
            ?? Origins.FirstOrDefault(choice => choice.Assets.Length > 0) ?? Origins[0];
        var item = new MusicController(Guid.NewGuid(), name)
        {
            AssetId = source.AssetId, TrackId = source.TrackId, Beats = DefaultBeats(source)
        };
        Record();
        Rebuild(new([.. Controllers, item], item.Id, null, 0));
    }

    [RelayCommand]
    public void Remove()
    {
        if (!CanRemove)
        {
            return;
        }
        Record();
        var index = Array.IndexOf(Rows, selected);
        var items = Rows.Where(row => row != selected).Select(row => row.Value).ToArray();
        var next = items.Length == 0 ? null : items[Math.Min(items.Length - 1, index)];
        Rebuild(new(items, next?.Id, null, 0));
    }

    [RelayCommand]
    public void Undo() => Restore(undo, redo);

    [RelayCommand]
    public void Redo() => Restore(redo, undo);

    private void Update(string? field, Func<MusicController, MusicController> edit)
    {
        if (refreshing || selected == null)
        {
            return;
        }
        var next = edit(selected.Value);
        if (next == selected.Value)
        {
            return;
        }
        Record(field);
        selected.Replace(next);
        OnPropertyChanged(field);
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(Status));
    }

    private MusicEditSnapshot Snapshot() => new(Controllers, Current?.Id, asset?.Id, Position, Range);

    private void Restore(Stack<MusicEditSnapshot> from, Stack<MusicEditSnapshot> to)
    {
        if (from.TryPop(out var previous))
        {
            to.Push(Snapshot());
            Rebuild(previous);
        }
    }

    private void Record(string? field = null)
    {
        if (field is null || field != coalesce)
        {
            undo.Push(Snapshot());
            redo.Clear();
            OnPropertyChanged(nameof(CanUndo));
            OnPropertyChanged(nameof(CanRedo));
        }
        coalesce = field;
    }

    private void Rebuild(MusicEditSnapshot snapshot)
    {
        Rows = snapshot.Controllers.Select(value => new MusicRow(value, references[value.Id].Count(),
            byOrigin[(value.TrackId, value.AssetId)])).ToArray();
        Select(Rows.FirstOrDefault(row => row.Value.Id == snapshot.Selected) ?? Rows.FirstOrDefault(),
            snapshot.AssetId, snapshot.Position, snapshot.Range);
    }

    private void Select(MusicRow? row, Guid? assetId, double position, TimelineRange? range = null)
    {
        coalesce = null;
        selected = row;
        origin = row?.Origin;
        asset = Assets.FirstOrDefault(item => item.Id == assetId) ?? Assets.FirstOrDefault();
        Pending = LoadAsync(position, range);
        Refresh();
    }

    private void Refresh()
    {
        refreshing = true;
        try
        {
            OnPropertyChanged(string.Empty);
        }
        finally
        {
            refreshing = false;
        }
    }
}
