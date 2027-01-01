using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Frames;
using NanoVideo.Desktop.Workbench;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly Dictionary<Guid, int> scoreSelections = [];

    private void InspectScore(Panel body, Guid id, EventScoreAsset score, bool editable, Action<EventScoreAsset> save)
    {
        var list = new ListBox
        {
            ItemsSource = score.Notes,
            MaxHeight = 180,
            // A virtualized row can lose its content while the inspector switches assets.
            ItemTemplate = new FuncDataTemplate<NoteEvent>((note, _) => note is null ? null : new TextBlock
            {
                Text = $"{note.Start.FormatClock(compact: true)} – {note.End.FormatClock(compact: true)}    ·    {note.Pitch}    ·    {note.Velocity:0.##}",
                FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis
            })
        };
        AutomationProperties.SetAutomationId(list, "DataAssetNotes");
        var fields = Column();
        fields.IsEnabled = editable;
        void Publish(NoteEvent[] notes, int[] channels, int selection, double? duration = null, double? offset = null)
        {
            var ordered = Enumerable.Range(0, notes.Length).OrderBy(i => notes[i].Start).ToArray();
            scoreSelections[id] = Math.Max(0, Array.IndexOf(ordered, selection));
            var updated = new EventScoreAsset
            {
                Notes = ordered.Select(i => notes[i]).ToArray(),
                Channels = channels.Length == 0 ? [] : ordered.Select(i => channels[i]).ToArray(),
                TrackNames = score.TrackNames.Length == 0 && notes.Length > 0 ? ["1"] : score.TrackNames,
                TrackKeys = score.TrackKeys,
                DurationSeconds = duration ?? Math.Max(score.DurationSeconds, notes.Select(n => n.End).DefaultIfEmpty().Max()),
                OffsetSeconds = offset ?? score.OffsetSeconds,
                Division = score.Division, BarCount = score.BarCount, Tempos = score.Tempos, Meters = score.Meters,
                Markers = score.Markers
            };
            updated.Validate();
            save(updated);
        }
        var timing = Column();
        timing.IsEnabled = editable;
        body.Children.Add(timing);
        AssetTime(timing, UiLanguage.Resource("SequenceDuration"), score.DurationSeconds,
            duration => Publish(score.Notes, score.Channels, list.SelectedIndex, duration),
            min: score.Notes.Select(note => note.End).DefaultIfEmpty().Max());
        AssetTime(timing, UiLanguage.Resource("DataAsset.Offset"), score.OffsetSeconds,
            offset => Publish(score.Notes, score.Channels, list.SelectedIndex, offset: offset));
        var add = WorkbenchIcon.Button("Plus", "InspectorInsert", () => _ = RunAsync(() =>
        {
            var start = list.SelectedItem is NoteEvent selected ? selected.End : score.DurationSeconds;
            Publish([.. score.Notes, new(start, start + .5, 0, 60, 1)],
                score.Channels.Length == 0 ? [] : [.. score.Channels, 1], score.Notes.Length);
            return Task.CompletedTask;
        }));
        var remove = WorkbenchIcon.Button("Trash", "ComponentRemove", () => _ = RunAsync(() =>
        {
            var index = list.SelectedIndex;
            if (index >= 0)
            {
                Publish(score.Notes.Where((_, i) => i != index).ToArray(),
                    score.Channels.Where((_, i) => i != index).ToArray(), Math.Max(0, index - 1));
            }
            return Task.CompletedTask;
        }));
        AutomationProperties.SetAutomationId(add, "DataAssetAddNote");
        AutomationProperties.SetAutomationId(remove, "DataAssetRemoveNote");
        timing.Children.Add(new InspectorRow(UiLanguage.Resource("InspectorMidiNotes", score.Notes.Length), Row(add, remove)));
        body.Children.Add(list);
        body.Children.Add(fields);
        remove.IsEnabled = score.Notes.Length > 0;
        list.SelectionChanged += (_, _) =>
        {
            fields.Children.Clear();
            var index = list.SelectedIndex;
            remove.IsEnabled = index >= 0;
            if (index < 0)
            {
                return;
            }
            scoreSelections[id] = index;
            var note = score.Notes[index];
            void Change(NoteEvent updated)
            {
                var notes = score.Notes.ToArray();
                notes[index] = updated;
                Publish(notes, score.Channels, index);
            }
            AssetTime(fields, UiLanguage.Resource("DataAsset.Start"), note.Start, v => Change(note with { Start = v }),
                min: 0, max: note.End);
            AssetTime(fields, UiLanguage.Resource("DataAsset.End"), note.End, v => Change(note with { End = v }), min: note.Start);
            AssetNumber(fields, UiLanguage.Resource("DataAsset.Track"), note.Track + 1,
                v => Change(note with { Track = (int)v - 1 }), true, 1, score.TrackNames.Length);
            AssetNumber(fields, UiLanguage.Resource("DataAsset.Pitch"), note.Pitch,
                v => Change(note with { Pitch = (int)v }), true, 0, 127);
            AssetNumber(fields, UiLanguage.Resource("DataAsset.Velocity"), note.Velocity,
                v => Change(note with { Velocity = (float)v }), false, 0, 1);
            AssetNumber(fields, UiLanguage.Resource("DataAsset.Channel"), score.Channels.ElementAtOrDefault(index) is > 0 and var c ? c : 1,
                v =>
                {
                    var channels = score.Channels.Length == 0 ? Enumerable.Repeat(1, score.Notes.Length).ToArray() : score.Channels.ToArray();
                    channels[index] = (int)v;
                    Publish(score.Notes, channels, index);
                }, true, 1, 16);
        };
        list.SelectedIndex = Math.Min(scoreSelections.GetValueOrDefault(id), score.Notes.Length - 1);
    }
}
