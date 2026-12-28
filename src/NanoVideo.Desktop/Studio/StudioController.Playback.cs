using NanoVideo.Pipeline;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using NanoVideo.Core.Frames;
using NanoVideo.Desktop.Playback;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Media;
using NanoVideo.Export.Worker;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly SkiaFrameView preview = new();
    private readonly PlaybackViewModel transport = new();
    private readonly AudioPlayer player = new();
    private readonly DispatcherTimer playbackTimer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private FramePipeline? pipeline;
    private CancellationTokenSource? loading;
    private CancellationTokenSource? exporting;
    private double position;
    private long lastFrame = -1;
    private bool resume;
    private bool waitingForFirstFrame;

    private void InitializePlayback()
    {
        var display = new PreviewPanel(transport, preview);
        tracks = new(transport);
        transport.Configure(Document, 0, true);
        transport.ToggleRequested += () => _ = RunAsync(TogglePlayback);
        transport.ImportRequested += () => _ = RunAsync(ImportAsync);
        transport.SeekRequested += Seek;
        Window.SetPanel(WorkbenchPanel.Preview, display);
        Window.SetPanel(WorkbenchPanel.Timeline, tracks);
        Menu("File", "Export", ExportAsync, Key.E);
        Menu("Playback", "Play", TogglePlayback);
        Menu("Playback", "ToStart", () =>
        {
            Seek(0);
            return Task.CompletedTask;
        });
        transport.ScrubStarted += () =>
        {
            resume = player.IsPlaying;
            player.Pause();
            playbackTimer.Stop();
            transport.Playing = false;
        };
        transport.ScrubFinished += () =>
        {
            if (resume)
            {
                _ = RunAsync(TogglePlayback);
            }
        };
        playbackTimer.Tick += (_, _) =>
        {
            var time = player.PositionSeconds - Document.Range.Start;
            if (pipeline is { } current && time >= current.Duration)
            {
                player.Pause();
                time = current.Duration;
            }
            if (!player.IsPlaying)
            {
                playbackTimer.Stop();
                transport.Playing = false;
                var error = player.Error;
                transport.Status = error ?? "";
            }
            UpdatePosition(time);
        };
        Opened += () =>
        {
            position = 0;
            display.Reset();
            transport.Configure(Document, 0, true);
            transport.SetPreviewHint("LoadingPreview");
            preview.Present(new(Document.Width, Document.Height), (_, _) => { });
            pipeline?.Dispose();
            pipeline = null;
            tracks.Clear();
        };
        Changed += () => _ = ReloadAsync();
        Window.Closed += (_, _) =>
        {
            loading?.Cancel();
            exporting?.Cancel();
            playbackTimer.Stop();
            player.Dispose();
            pipeline?.Dispose();
        };
    }

    private async Task ReloadAsync()
    {
        if (KeepRunningVersion && pipeline is not null && playbackTimeline == Document.TimelineId)
        {
            transport.Status = CompilationStatus ?? UiLanguage.Get("UsingLastBuild");
            return;
        }
        var wasPlaying = player.IsPlaying && playbackTimeline == Document.TimelineId;
        loading?.Cancel();
        loading?.Dispose();
        loading = new();
        var token = loading.Token;
        player.Stop();
        resume = false;
        playbackTimer.Stop();
        transport.Playing = false;
        transport.CanPlay = false;
        if (File is not { } file)
        {
            return;
        }
        var analyzing = true;
        waitingForFirstFrame = pipeline is null || waitingForFirstFrame;
        ShowAnalysis(UiLanguage.Resource("Analyzing"));
        try
        {
            if (!TryPlaybackFile(file, out var playback, out var status))
            {
                ShowAnalysis(status);
                return;
            }
            var trusted = trust.Allows(playback.Document);
            var progress = new Progress<SpectrumProgress>(value =>
            {
                if (analyzing && !token.IsCancellationRequested)
                {
                    ShowAnalysis(SpectrumStatus(value));
                }
            });
            var previewBackends = new Dictionary<string, string>();
            var loaded = await Task.Run(() => FramePipeline.LoadAsync(playback, token, trusted, progress, previewDecodeMode,
                (source, backend, reason) => Dispatcher.UIThread.Post(() =>
                {
                    if (!token.IsCancellationRequested)
                    {
                        previewBackends[source] = BackendText(UiLanguage.Get("DecoderBackend"), backend, source, reason);
                        ToolTip.SetTip(preview, string.Join(Environment.NewLine, previewBackends.Values));
                    }
                })), token);
            if (token.IsCancellationRequested)
            {
                loaded.Dispose();
                return;
            }
            var previous = pipeline;
            pipeline = loaded;
            ToolTip.SetTip(preview, null);
            playbackTimeline = Document.TimelineId;
            previous?.Dispose();
            transport.Configure(Document, loaded.Duration);
            if (restoreRange is { } view && view.Duration == loaded.Duration &&
                view.ContentDuration == transport.Range.ContentDuration)
            {
                transport.Range = view;
            }
            restoreRange = null;
            ShowTracks(loaded);
            var empty = loaded.Duration <= 0;
            transport.CanPlay = !empty;
            waitingForFirstFrame &= !empty;
            transport.SetPreviewHint(empty ? "ImportForPreview" : waitingForFirstFrame ? "PreparingFrame" : null);
            lastFrame = -1;
            transport.Status = "";
            UpdatePosition(position);
            if (wasPlaying)
            {
                await TogglePlayback();
            }
            if (CompilationStatus is { Length: > 0 } detail)
            {
                transport.Status = detail;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested)
            {
                pipeline?.Dispose();
                pipeline = null;
                tracks.Clear();
                transport.Configure(Document, 0, true);
                transport.EmptyPreview = ex.Message;
                preview.Present(new(Document.Width, Document.Height), (_, _) => { });
                transport.Status = ex.Message;
            }
        }
        finally
        {
            analyzing = false;
        }

        void ShowAnalysis(UiLabel message)
        {
            transport.Status = message.ToString();
            if (waitingForFirstFrame)
            {
                transport.SetPreviewLabel(message);
            }
        }
    }

    private static UiLabel SpectrumStatus(SpectrumProgress progress) => progress.Stage switch
    {
        SpectrumStage.CheckingCache => UiLanguage.Resource("CheckingSpectrum"),
        SpectrumStage.Waiting => UiLanguage.Resource("WaitingForSpectrum"),
        SpectrumStage.Decoding => UiLanguage.Resource("DecodingStereo"),
        SpectrumStage.Transforming => UiLanguage.Resource("ComputingSpectrum",
            progress.CompletedFrames * 100L / progress.TotalFrames),
        SpectrumStage.Normalizing => UiLanguage.Resource("NormalizingSpectrum"),
        SpectrumStage.Saving => UiLanguage.Resource("SavingSpectrum"),
        _ => throw new ArgumentOutOfRangeException(nameof(progress))
    };

    private Task TogglePlayback()
    {
        if (pipeline is null || !transport.CanPlay)
        {
            return Task.CompletedTask;
        }
        if (player.IsPlaying)
        {
            player.Pause();
            playbackTimer.Stop();
            transport.Playing = false;
        }
        else
        {
            if (position >= pipeline.Duration)
            {
                UpdatePosition(0);
            }
            transport.Status = "";
            player.Play(pipeline.Mix, position + Document.Range.Start, Document.Range.Start + pipeline.Duration);
            transport.Playing = true;
            playbackTimer.Start();
        }
        return Task.CompletedTask;
    }

    private void Seek(double time)
    {
        if (player.IsPlaying)
        {
            player.Seek(Math.Max(0, time + Document.Range.Start));
        }
        UpdatePosition(time);
    }

    private void UpdatePosition(double time)
    {
        if (pipeline is not { } current)
        {
            return;
        }
        position = Math.Clamp(time, 0, current.Duration);
        var fps = Document.FrameRate;
        transport.SetPosition(position);
        var index = (long)Math.Floor(Math.BitIncrement(position * fps.Numerator / fps.Denominator));
        if (index == lastFrame)
        {
            return;
        }
        lastFrame = index;
        transport.Beat = current.Score?.PositionAt(position + Document.Range.Start) is { } beat
            ? $"{beat.Bar}.{beat.Beat}    {beat.Numerator}/{beat.Denominator}    {beat.Bpm:0.##} BPM" : "";
        pendingFrame = (current, new(index, fps), loading?.Token ?? default);
        if (!presenting)
        {
            _ = PresentAsync();
        }
    }

    private (FramePipeline Pipeline, FrameContext Frame, CancellationToken Token)? pendingFrame;
    private bool presenting;

    private async Task PresentAsync()
    {
        presenting = true;
        while (pendingFrame is { } request)
        {
            pendingFrame = null;
            var token = request.Token;
            try
            {
                var render = await request.Pipeline.EvaluateAsync(request.Frame, token);
                if (!token.IsCancellationRequested && (player.IsPlaying || request.Frame.FrameIndex == lastFrame))
                {
                    if (waitingForFirstFrame)
                    {
                        waitingForFirstFrame = false;
                        transport.EmptyPreview = "";
                    }
                    preview.Present(request.Pipeline.Size, (canvas, _) =>
                    {
                        try
                        {
                            render(canvas);
                        }
                        catch (Exception error)
                        {
                            Dispatcher.UIThread.Post(() => ShowError(token, error));
                        }
                    });
                }
            }
            catch (Exception ex)
            {
                ShowError(token, ex);
            }
        }
        presenting = false;

        void ShowError(CancellationToken token, Exception error)
        {
            if (token.IsCancellationRequested)
            {
                return;
            }
            transport.Status = error.Message;
            if (waitingForFirstFrame)
            {
                transport.EmptyPreview = error.Message;
            }
        }
    }

    private static string BackendText(string operation, string backend, string? source, string? reason)
    {
        var name = source is null ? operation : $"{operation} · {source}";
        return string.IsNullOrEmpty(reason) ? $"{name}    {backend}" : $"{name}    {backend} ({reason})";
    }

    private async Task ExportAsync()
    {
        if (exporting is not null)
        {
            return;
        }
        if (pipeline is null || pipeline.Duration <= 0)
        {
            throw new InvalidOperationException(UiLanguage.Get("ExportEmptyTimeline"));
        }
        await FlushScriptAsync();
        if (pendingRefresh)
        {
            throw new InvalidOperationException(UiLanguage.Get("ExportRefreshAssets"));
        }
        if (code.HasUnappliedChanges || CompilationStatus is not null)
        {
            throw new InvalidOperationException(UiLanguage.Get("ExportFixScripts"));
        }
        if (!trust.Allows(Document))
        {
            throw new InvalidOperationException(UiLanguage.Get("ExportTrustScripts"));
        }
        if (File is not { } file)
        {
            throw new InvalidOperationException(UiLanguage.Get("SaveProjectFirst"));
        }
        var picked = await Window.StorageProvider.SaveFilePickerAsync(new()
        {
            Title = UiLanguage.Get("VideoExport"), DefaultExtension = "mp4", SuggestedFileName = file.Document.TimelineName + ".mp4",
            FileTypeChoices = [new("MP4") { Patterns = ["*.mp4"] }]
        });
        if (picked?.TryGetLocalPath() is not { } path)
        {
            return;
        }

        var replace = System.IO.File.Exists(path);
        if (replace && await Choose(Window, UiLanguage.Get("ConfirmReplace"), UiLanguage.Format("ReplaceVideoPrompt", path),
            UiLanguage.Get("Replace"), UiLanguage.Get("Cancel")) != 1)
        {
            return;
        }
        var settings = file.Document.Export;
        var draft = new ExportOptionsViewModel(settings);
        var buttons = Row();
        var options = Dialog(UiLanguage.Get("ExportSettings"), Column(Label($"{model.CanvasSizeText}    {model.FrameRateText}    MP4", 16),
            new ExportOptionsView { DataContext = draft }, buttons));
        buttons.Children.Add(Button(UiLanguage.Get("StartExport"), () => options.Close(true), true));
        buttons.Children.Add(Button(UiLanguage.Get("Cancel"), options.Close));
        if (!await options.ShowDialog<bool>(Window) || file != File || !trust.Allows(file.Document))
        {
            return;
        }
        var snapshot = file with { Document = file.Document with { Export = draft.Build() } };
        if (!Equals(settings, snapshot.Document.Export))
        {
            Edit(snapshot.Document);
        }

        using var cancel = new CancellationTokenSource();
        exporting = cancel;
        var bar = new ProgressBar { Minimum = 0, Maximum = 1 };
        var status = Label(UiLanguage.Get("PreparingExport"));
        var backends = new List<string>();
        var details = Label("");
        details.IsVisible = false;
        var diagnostic = new Progress<ExportEvent>(value =>
        {
            var label = UiLanguage.Get(value.Kind == ExportEventKind.Encoder ? "EncoderBackend" : "DecoderBackend");
            backends.Add(BackendText(label, value.Backend!, value.Source, value.Message));
            details.Text = string.Join(Environment.NewLine, backends.TakeLast(4));
            ToolTip.SetTip(details, string.Join(Environment.NewLine, backends));
            details.IsVisible = true;
        });
        var dialog = Dialog(UiLanguage.Get("VideoExport"), Column(status, bar, details, Button(UiLanguage.Get("Cancel"), cancel.Cancel)));
        dialog.Closing += (_, _) => cancel.Cancel();
        dialog.Show(Window);
        var progress = new Progress<double>(fraction =>
        {
            bar.Value = fraction;
            status.Text = UiLanguage.Format("ExportingVideo", Math.Min(fraction, fraction < 1 ? .99 : 1));
        });
        var spectrumProgress = new Progress<SpectrumProgress>(value => status.Text = SpectrumStatus(value).ToString());
        try
        {
            await Task.Run(() => VideoExport.RunAsync(snapshot, path, cancel.Token, progress, trusted: true,
                overwrite: replace, spectrumProgress: spectrumProgress, diagnostic: ((IProgress<ExportEvent>)diagnostic).Report));
            await Choose(Window, UiLanguage.Get("ExportComplete"), path, UiLanguage.Get("Ok"));
        }
        finally
        {
            exporting = null;
            if (dialog.IsVisible)
            {
                dialog.Close();
            }
        }
    }
}
