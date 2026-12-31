using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Source;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Media;

namespace NanoVideo.Desktop.Music;

internal sealed partial class MusicEditorViewModel
{
    private CancellationTokenSource? operation;
    private bool analyzing;
    private string message = "";

    [ObservableProperty]
    private decimal? bpm;

    [ObservableProperty]
    private decimal? firstSeconds;

    [ObservableProperty]
    private decimal? lengthSeconds;

    public Task Pending { get; private set; } = Task.CompletedTask;
    public SourcePlayer? Preview { get; private set; }
    public BeatMap Beats => Current?.BeatsFor(asset?.Id ?? Guid.Empty) ?? Preview?.MidiGrid ?? BeatMap.Empty;
    public string BeatCount => UiLanguage.Format("MusicBeatCount", Beats.Points.Length);
    public bool CanEdit => Duration > 0 && !Busy;
    public bool CanScale => CanEdit && Beats.Bpm > 0 && Beats.Points.Length > 0;
    public bool CanDetect => !Busy && Preview?.PreviewPcm != null;
    public bool CanRetry => !Busy && asset != null && Preview == null;
    public bool Busy => operation is not null;
    public bool Weak => Beats.Points.Length > 0 && !Beats.IsReliable;
    public string Status => Busy ? UiLanguage.Get(analyzing ? "MusicAnalyzing" : "MusicOpening") :
        !CanSave ? UiLanguage.Get("MusicInvalid") : message.Length > 0 ? message :
        Beats.Points.Length == 0 ? "" : Weak ? UiLanguage.Format("MusicWeak", Beats.Confidence) :
        Beats.Confidence < 1 ? UiLanguage.Format("MusicDetected", Beats.Confidence) : "";

    private BeatMap? DefaultBeats(MusicOrigin source) => source.AssetId == null && source.TrackId == null
        ? BeatMap.Manual(120, 0, compositionDuration > 0 ? compositionDuration : 30) : null;

    [RelayCommand]
    private void Retry()
    {
        if (CanRetry)
        {
            Select(selected, asset!.Id, 0);
        }
    }

    private async Task LoadAsync(double position, TimelineRange? range)
    {
        Stop();
        operation?.Cancel();
        operation = null;
        analyzing = false;
        message = "";
        var previous = Preview;
        if (previous?.Asset.Id != asset?.Id)
        {
            Preview = null;
            Tracks = [];
            ScopeChanged?.Invoke();
            previous?.Dispose();
        }
        if (asset != null && Preview == null)
        {
            ResetScope(0, 0);
            using var stop = new CancellationTokenSource();
            operation = stop;
            try
            {
                var source = await SourcePlayer.OpenMusicAsync(file, asset, stop.Token);
                if (stop.IsCancellationRequested || disposed)
                {
                    source.Dispose();
                    return;
                }
                Preview = source;
            }
            catch (Exception error)
            {
                if (stop.IsCancellationRequested || disposed)
                {
                    return;
                }
                message = error.Message;
            }
            finally
            {
                if (operation == stop)
                {
                    operation = null;
                }
            }
        }
        if (asset is null && !Manual && selected != null)
        {
            message = UiLanguage.Get("MusicMissing");
        }
        var duration = Preview?.DurationSeconds ?? 0;
        if (Manual)
        {
            var map = Beats;
            var end = map.Points.Length > 0 && map.Bpm > 0 ? map.Points[^1] + 60 / map.Bpm : 0;
            duration = range?.Duration ?? Math.Max(compositionDuration, end);
            if (duration == 0)
            {
                duration = 30;
            }
        }
        var names = Preview?.Score?.TrackNames ?? [];
        Tracks = [UiLanguage.Get("MusicAll"), .. names.Select((name, i) => $"{i + 1}  {name}")];
        ResetScope(duration, position);
        if (range is { Span: > 0 } view && view.Duration == duration)
        {
            SetRange(view);
        }
        ResetInputs();
        Refresh();
        OnPropertyChanged(nameof(TrackIndex));
    }

    private void ResetInputs()
    {
        Bpm = Beats.Bpm > 0 ? (decimal)Beats.Bpm : 120;
        FirstSeconds = (decimal)Beats.FirstBeatSeconds;
        LengthSeconds = (decimal)Duration;
    }

    [RelayCommand]
    public void CancelOperation()
    {
        operation?.Cancel();
        operation = null;
        analyzing = false;
        message = "";
        Refresh();
    }

    [RelayCommand]
    public async Task DetectAsync()
    {
        if (asset is null || !CanDetect)
        {
            return;
        }
        Stop();
        using var stop = new CancellationTokenSource();
        operation = stop;
        analyzing = true;
        message = "";
        Refresh();
        try
        {
            var path = AssetCatalog.ResolvePlayback(file, asset);
            var map = await new BeatAnalysisStore(file.DirectoryPath, asset.ImportSettings).AnalyzeAsync(path, stop.Token);
            if (!stop.IsCancellationRequested && !disposed)
            {
                if (map.Points.Length == 0)
                {
                    message = UiLanguage.Get("MusicNoBeats");
                }
                else
                {
                    SetBeats(map);
                }
            }
        }
        catch (Exception error)
        {
            if (!stop.IsCancellationRequested)
            {
                message = error.Message;
            }
        }
        finally
        {
            if (operation == stop)
            {
                operation = null;
                analyzing = false;
                Refresh();
            }
        }
    }

    [RelayCommand]
    public void Generate()
    {
        var duration = Manual ? (double)(LengthSeconds ?? 0) : Duration;
        var speed = (double)(Bpm ?? 0);
        var start = (double)(FirstSeconds ?? -1);
        if (speed is <= 0 or > AudioMix.SAMPLE_RATE * 60 || start < 0 || start >= duration ||
            duration >= TimeSpan.MaxValue.TotalSeconds || (duration - start) * speed / 60 > Array.MaxLength)
        {
            Report(UiLanguage.Get("MusicInvalidBeats"));
            return;
        }
        var map = BeatMap.Manual(speed, start, duration);
        SetBeats(map);
        if (Manual)
        {
            ResetScope(duration, start);
            ResetInputs();
        }
        Seek(start);
    }

    [RelayCommand]
    public void Half() => Scale(.5);

    [RelayCommand]
    public void DoubleTempo() => Scale(2);

    private void Scale(double factor)
    {
        if (CanScale)
        {
            SetBeats(Beats.ScaleTempo(factor, Duration));
        }
    }

    [RelayCommand]
    public void AddBeat()
    {
        if (CanEdit && Position < Duration)
        {
            SetBeats(Beats.Add(Position));
        }
    }

    [RelayCommand]
    public void RemoveBeat()
    {
        var index = Array.BinarySearch(Beats.Points, Position);
        if (index >= 0 && CanEdit)
        {
            SetBeats(Beats.Remove(index));
        }
    }

    public BeatMap PreviewMove(int index, double time)
    {
        var map = Beats;
        if ((uint)index >= map.Points.Length || !CanEdit || time < 0 || time >= Duration)
        {
            return map;
        }
        return index == 0 ? map.SetFirst(time, Duration) : map.Move(index, time);
    }

    public void MoveBeat(int index, double time)
    {
        var map = PreviewMove(index, time);
        SetBeats(map);
        Seek(time);
    }

    private void SetBeats(BeatMap map)
    {
        if (selected is null || map == Beats || !map.IsValid)
        {
            return;
        }
        Stop();
        Record();
        var controller = selected.Value;
        if (controller.TrackId.HasValue && asset != null)
        {
            var corrected = new Dictionary<Guid, BeatMap>(controller.AssetBeats) { [asset.Id] = map };
            selected.Replace(controller with { AssetBeats = corrected });
        }
        else
        {
            selected.Replace(controller with { Beats = map });
        }
        message = "";
        ResetInputs();
        ScopeChanged?.Invoke();
        Refresh();
    }

    public void Report(string text)
    {
        message = text;
        OnPropertyChanged(nameof(Status));
    }
}
