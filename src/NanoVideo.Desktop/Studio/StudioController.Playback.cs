using System.Diagnostics;
using NanoVideo.Pipeline;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Export.Worker;
using NanoVideo.Media;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    internal bool OutputTrusted => trust.IsTrusted;
    internal long TrustGeneration => trust.Generation;
    internal Action<ScriptLog> OutputLog(Guid id, string? versionId) => LogSink("Export", id, versionId);

    private readonly SkiaFrameView preview = new();
    private readonly PlaybackViewModel transport = new();
    private readonly AudioPlayer player = new();
    private readonly PlaybackTicker playbackTimer = new();
    private readonly AdaptivePreview adaptivePreview = new();
    private FramePipeline? pipeline;
    private CancellationTokenSource? frameLifetime;
    private StudioTaskHandle? loading;
    private StudioTaskHandle? exporting;
    private double position;
    private long lastFrame = -1;
    private int lastDivisor = 1;
    private bool scrubbing;
    private bool lastSimplified;
    private CancellationTokenSource? seeking;
    private readonly DispatcherTimer seekHint = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private bool resume;
    private bool waitingForFirstFrame;

    private void InitializePlayback()
    {
        seekHint.Tick += (_, _) =>
        {
            seekHint.Stop();
            transport.RebuildingFrame = frameLifetime is not null && !transport.Playing && presenting;
        };
        var display = new PreviewPanel(transport, preview);
        tracks = new(transport);
        transport.Configure(Document, 0, true);
        transport.ToggleRequested += () => _ = RunAsync(TogglePlayback);
        transport.ImportRequested += () => _ = RunAsync(ImportAsync);
        transport.RetryPreviewRequested += () => _ = ReloadAsync();
        transport.SeekRequested += Seek;
        transport.QualityRequested += value => _ = RunAsync(() =>
        {
            host.Configure(host.Settings with { PreviewQuality = value.ToString() });
            return Task.CompletedTask;
        });
        transport.QualityChanged += () =>
        {
            adaptivePreview.Reset();
            if (frameLifetime is not null && (transport.Playing || scrubbing))
            {
                previewGeneration++;
                lastFrame = -1;
                UpdatePosition(position, transport.Playing);
            }
        };
        transport.BeatSourceChanged += UpdateBeat;
        Window.SetPanel(WorkbenchPanel.Preview, display);
        Window.SetPanel(WorkbenchPanel.Timeline, tracks);
        Menu("File", "Export", ExportAsync, Key.E);
        Menu("Playback", "Play", TogglePlayback);
        Menu("Playback", "MusicSources", () => ManageMusicAsync());
        Menu("Playback", "ToStart", () =>
        {
            Seek(0);
            return Task.CompletedTask;
        });
        transport.ScrubStarted += () =>
        {
            scrubbing = true;
            previewGeneration++;
            lastFrame = -1;
            resume = player.IsPlaying;
            player.Pause();
            playbackTimer.Stop();
            transport.Playing = false;
        };
        transport.ScrubFinished += () =>
        {
            scrubbing = false;
            // 结束拖动后即使目标帧号不变，也必须取原始素材并清除在途代理。
            if (resume)
            {
                _ = RunAsync(TogglePlayback);
            }
            else if (frameLifetime is not null && (lastSimplified || lastDivisor != 1 || lastFrame < 0))
            {
                UpdatePosition(position);
            }
        };
        playbackTimer.Tick += () =>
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
            UpdatePosition(time, transport.Playing);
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
        SequenceEditor.PreviewRequested += draft =>
        {
            var snapshot = ClipLinks.Propagate(Document, draft);
            if (TryRefreshFrame(snapshot) && dragDocument is not null)
            {
                SequenceEditor.FieldPreview = snapshot.Sequence;
            }
        };
        Window.Closed += (_, _) =>
        {
            CancelPreview();
            exporting?.RequestCancel();
            playbackTimer.Stop();
            player.Dispose();
            pipeline?.Dispose();
        };
    }

    private bool TryRefreshFrame(ProjectDocument snapshot)
    {
        if (pipeline is null || frameLifetime is null || loading is { Completion.IsCompleted: false } ||
            HasBlockingError && !KeepRunningVersion)
        {
            return false;
        }
        if (KeepRunningVersion)
        {
            snapshot = FallbackDocument(snapshot);
        }
        if (!pipeline.TryUpdateVisuals(snapshot, dragDocument is not null))
        {
            return false;
        }
        if (dragDocument is null)
        {
            previewGeneration++;
        }
        lastFrame = -1;
        UpdatePosition(position);
        return true;
    }

    private void CancelPreview()
    {
        // Frame evaluation and decoder callbacks outlive the load task.
        frameLifetime?.Cancel();
        frameLifetime?.Dispose();
        frameLifetime = null;
        pendingFrame = null;
        scrubbing = false;
        adaptivePreview.Reset();
        transport.PreviewDivisor = 1;
        loading?.RequestCancel();
        loading = null;
        transport.SetAnalysis(null);
        transport.CanRetryPreview = false;
    }

    private async Task ReloadAsync()
    {
        if (KeepRunningVersion && pipeline is not null && playbackTimeline == Document.TimelineId)
        {
            transport.Status = CompilationStatus ?? UiLanguage.Get("UsingLastBuild");
            return;
        }
        var wasPlaying = player.IsPlaying && playbackTimeline == Document.TimelineId;
        CancelPreview();
        player.Stop();
        resume = false;
        playbackTimer.Stop();
        transport.Playing = false;
        transport.CanPlay = false;
        if (File is not { } file)
        {
            return;
        }
        waitingForFirstFrame = pipeline is null || waitingForFirstFrame;
        if (!TryPlaybackFile(file, out var playback, out var status))
        {
            transport.Status = status;
            if (waitingForFirstFrame)
            {
                transport.EmptyPreview = status;
            }
            return;
        }
        frameLifetime = new();
        var lifetime = frameLifetime.Token;
        transport.SetPreviewHint(null);
        var scope = playback.Document.Name == playback.Document.TimelineName ? playback.Document.Name
            : $"{playback.Document.Name} · {playback.Document.TimelineName}";
        var handle = host.Tasks.Submit(new StudioTask("Tasks.Preview",
            context => LoadPreviewAsync(playback, wasPlaying, lifetime, context), scope, keepHistory: pipeline is null)
        {
            ScopeId = Operations.Id
        });
        loading = handle;
        transport.SetAnalysis(taskCenter.CurrentTasks.FirstOrDefault(row => row.Id == handle.Id), waitingForFirstFrame);
        try
        {
            await handle.Completion;
        }
        catch (Exception ex)
        {
            if (!lifetime.IsCancellationRequested)
            {
                CancelPreview();
                pipeline?.Dispose();
                pipeline = null;
                tracks.Clear();
                transport.Configure(Document, 0, true);
                preview.Present(new(Document.Width, Document.Height), (_, _) => { });
                if (ex is OperationCanceledException)
                {
                    transport.Status = "";
                    transport.SetPreviewHint("Tasks.Cancelled");
                    transport.CanRetryPreview = true;
                }
                else
                {
                    ReportFailure("Preview", ex, Document.TimelineId);
                    transport.EmptyPreview = ex.Message;
                    transport.Status = ex.Message;
                    transport.CanRetryPreview = true;
                }
            }
        }
        finally
        {
            if (loading == handle)
            {
                loading = null;
                transport.SetAnalysis(null);
            }
        }
    }

    private async Task LoadPreviewAsync(ProjectFile playback, bool wasPlaying, CancellationToken lifetime, StudioTaskContext context)
    {
        var token = context.CancellationToken;
        var trusted = trust.Allows(playback.Document);
        var mode = previewDecodeMode;
        var progress = new MediaTaskProgress(context);
        var previewBackends = new Dictionary<string, string>();
        context.ReportProgress(new("Analyzing"));
        var loaded = await Task.Run(() => FramePipeline.LoadAsync(playback, token, trusted, progress, mode,
            (source, backend, reason) => Dispatcher.UIThread.Post(() =>
            {
                if (!lifetime.IsCancellationRequested)
                {
                    previewBackends[source] = MediaTaskProgress.BackendText(UiLanguage.Get("DecoderBackend"), backend, source, reason);
                    ToolTip.SetTip(preview, string.Join(Environment.NewLine, previewBackends.Values));
                }
            })), token);
        try
        {
            lifetime.ThrowIfCancellationRequested();
            context.EnterCommit();
        }
        catch
        {
            loaded.Dispose();
            throw;
        }
        var previous = pipeline;
        loaded.ScriptLogged += LogSink("Preview");
        pipeline = loaded;
        ToolTip.SetTip(preview, null);
        playbackTimeline = Document.TimelineId;
        previous?.Dispose();
        transport.Configure(Document, loaded.Duration, beatSources: loaded.BeatTracks);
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
        transport.SetAnalysis(null);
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
            UpdatePosition(player.PositionSeconds - Document.Range.Start);
        }
        else
        {
            if (position >= pipeline.Duration)
            {
                UpdatePosition(0);
            }
            SourceMonitor.Pause();
            transport.Status = "";
            player.Play(pipeline.Mix, position + Document.Range.Start, Document.Range.Start + pipeline.Duration);
            transport.Playing = true;
            if (transport.SimplifiedPreview && !lastSimplified)
            {
                UpdatePosition(position);
            }
            playbackTimer.Start(TopLevel.GetTopLevel(preview) ?? Window);
        }
        return Task.CompletedTask;
    }

    private void Seek(double time)
    {
        if (player.IsPlaying)
        {
            player.Seek(Math.Max(0, time + Document.Range.Start));
            previewGeneration++;
            lastFrame = -1;
        }
        UpdatePosition(time);
    }

    private void UpdateBeat()
    {
        transport.Beat = pipeline?.BeatAt(position + Document.Range.Start, transport.BeatTrackId) is { } beat
            ? $"{beat.Bar}.{beat.Beat}    {beat.Numerator}/{beat.Denominator}    {beat.Bpm:0.##} BPM" : "";
    }

    private void UpdatePosition(double time, bool predict = false)
    {
        if (pipeline is not { } current)
        {
            return;
        }
        position = Math.Clamp(time, 0, current.Duration);
        var fps = Document.FrameRate;
        transport.SetPosition(position);
        var index = playbackTimer.FrameAt(position, current.Duration, fps, predict);
        var divisor = adaptivePreview.Select(transport.Quality, transport.Playing, scrubbing, current.CanScalePreview);
        var simplify = transport.ShouldSimplify(scrubbing);
        if (index == lastFrame && divisor == lastDivisor && simplify == lastSimplified)
        {
            return;
        }
        if (simplify != lastSimplified || lastDivisor != divisor && divisor == 1 && !transport.Playing && !scrubbing)
        {
            previewGeneration++;
        }
        // 仅放弃已被新定位替代的计算。连续播放不取消在途帧，否则慢效果会一直没有输出。
        if (scrubbing || lastSimplified != simplify || !transport.Playing)
        {
            seeking?.Cancel();
        }
        lastFrame = index;
        lastDivisor = divisor;
        lastSimplified = simplify;
        UpdateBeat();
        PreviewSample? sample = null;
        var profile = divisor == 1 && !simplify ? null : new PreviewRender(divisor) { Simplified = simplify };
        if (PreviewRequested is { } observe)
        {
            sample = new(index, profile ??= new());
            observe(sample);
        }
        pendingFrame = new(current, new(index, fps), frameLifetime?.Token ?? default, previewGeneration, profile, sample,
            predict ? Stopwatch.GetTimestamp() : 0, current.CanScalePreview && transport.Quality == PreviewQuality.Auto);
        if (!presenting)
        {
            _ = PresentAsync();
        }
    }

    internal event Action<PreviewSample>? PreviewRequested;
    private PreviewRequest? pendingFrame;
    private bool presenting;

    private async Task PresentAsync()
    {
        presenting = true;
        while (pendingFrame is { } request)
        {
            pendingFrame = null;
            var token = request.Token;
            using var seek = !transport.Playing ? CancellationTokenSource.CreateLinkedTokenSource(token) : null;
            seeking = seek;
            if (seek is not null && !waitingForFirstFrame && !seekHint.IsEnabled)
            {
                seekHint.Start();
            }
            try
            {
                var render = await request.Pipeline.EvaluatePreviewAsync(request.Frame, seek?.Token ?? token, request.Profile);
                if (seek?.IsCancellationRequested == true)
                {
                    continue;
                }
                // 暂停时同一帧也可能已有更新的拖动位置在等待。
                if (!token.IsCancellationRequested && request.Generation == previewGeneration &&
                    (player.IsPlaying || dragDocument is not null || pendingFrame is null))
                {
                    SequenceEditor.FrameReady(request.Pipeline);
                    if (waitingForFirstFrame)
                    {
                        waitingForFirstFrame = false;
                        transport.EmptyPreview = "";
                    }
                    var divisor = request.Profile?.Divisor ?? 1;
                    transport.PreviewDivisor = divisor;
                    transport.ShowingSimplified = request.Profile?.Simplified == true;
                    transport.RebuildingFrame = false;
                    seekHint.Stop();
                    request.Sample?.Submit();
                    var offset = Document.Range.Start;
                    var requested = request.Requested;
                    var work = requested == 0 ? TimeSpan.Zero : Stopwatch.GetElapsedTime(requested);
                    preview.Present(request.Pipeline.Size, (canvas, context) =>
                    {
                        if (token.IsCancellationRequested || request.Generation != Volatile.Read(ref previewGeneration))
                        {
                            return;
                        }
                        try
                        {
                            var begin = Stopwatch.GetTimestamp();
                            render(canvas);
                            request.Sample?.Complete(context, render, () => player.PositionSeconds - offset);
                            var first = Interlocked.Exchange(ref requested, 0L);
                            if (first != 0)
                            {
                                playbackTimer.Observe(first);
                                if (request.Adaptive)
                                {
                                    var fps = request.Frame.FrameRate;
                                    adaptivePreview.Observe(divisor, (work + Stopwatch.GetElapsedTime(begin)).TotalSeconds,
                                        (double)fps.Denominator / fps.Numerator);
                                }
                            }
                        }
                        catch (Exception error)
                        {
                            Dispatcher.UIThread.Post(() => ShowError(token, error, request.Generation));
                        }
                    });
                }
            }
            catch (OperationCanceledException) when (seek?.IsCancellationRequested == true || token.IsCancellationRequested)
            {
                // 下一次定位请求会复用已经完成的模拟步。
            }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested && request.Generation == previewGeneration && pendingFrame is null)
                {
                    SequenceEditor.FrameReady(request.Pipeline);
                }
                ShowError(token, ex, request.Generation);
            }
            finally
            {
                seeking = null;
            }
        }
        seekHint.Stop();
        transport.RebuildingFrame = false;
        presenting = false;

        void ShowError(CancellationToken token, Exception error, long generation)
        {
            if (token.IsCancellationRequested || generation != previewGeneration)
            {
                return;
            }
            ReportFailure("Preview", error, Document.TimelineId);
            transport.Status = error.Message;
            if (waitingForFirstFrame)
            {
                transport.EmptyPreview = error.Message;
            }
        }
    }

    private async Task ExportAsync()
    {
        if (exporting is not null)
        {
            return;
        }
        await FlushScriptAsync();
        if (File is not { } file)
        {
            throw new InvalidOperationException(UiLanguage.Get("SaveProjectFirst"));
        }
        var (proceed, version) = await ChooseExportVersionAsync(file);
        if (!proceed)
        {
            return;
        }
        if (version is null && (pipeline is null || pipeline.Duration <= 0))
        {
            throw new InvalidOperationException(UiLanguage.Get("ExportEmptyTimeline"));
        }
        if (version is null && pendingRefresh)
        {
            throw new InvalidOperationException(UiLanguage.Get("ExportRefreshAssets"));
        }
        if (version is null && (code.HasUnappliedChanges || CompilationStatus is not null))
        {
            throw new InvalidOperationException(UiLanguage.Get("ExportFixScripts"));
        }
        if (!trust.Allows(Document))
        {
            throw new InvalidOperationException(UiLanguage.Get("ExportTrustScripts"));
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

        var target = new ExportTarget(path);
        var replace = target.Exists;
        if (replace && await Choose(Window, UiLanguage.Get("ConfirmReplace"), UiLanguage.Format("ReplaceVideoPrompt", path),
            UiLanguage.Get("Replace"), UiLanguage.Get("Cancel")) != 1)
        {
            return;
        }
        if (version is not null)
        {
            CheckVariantFile(file);
            await ExportSnapshotAsync(file, target, replace, version);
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

        await ExportSnapshotAsync(snapshot, target, replace);
    }

    internal Task ExportSnapshotAsync(ProjectFile snapshot, string path, bool replace, string? versionId = null) =>
        ExportSnapshotAsync(snapshot, new ExportTarget(path), replace, versionId);

    private async Task ExportSnapshotAsync(ProjectFile snapshot, ExportTarget target, bool replace, string? versionId = null)
    {
        target.Verify();
        var output = new StudioOutputService(this, snapshot);
        var session = consoleSession;
        using var frozen = await Operations.RunAsync("Tasks.FreezeOutput", context => Task.Run(async () =>
        {
            var result = await output.FreezeAsync(versionId, context.CancellationToken);
            try
            {
                context.EnterCommit();
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }, context.CancellationToken), canCancel: true);
        if (closing || session != consoleSession || !output.SessionCurrent)
        {
            throw new OperationCanceledException();
        }
        var sink = LogSink("Export", Guid.NewGuid(), versionId);
        target.Verify();
        exporting = host.Tasks.Submit(VideoExport.CreateTask(frozen, target, output.Trusted, replace, Operations.Id, sink,
            output.CheckBeforeStart));
        try
        {
            Window.TaskCenter.ShowTasks();
            await exporting.Completion;
            if (StudioOutputService.ShouldRetain(frozen))
            {
                try
                {
                    await Operations.RunAsync("Tasks.RetainOutput", context => Task.Run(() =>
                        output.RetainAsync(frozen, context.CancellationToken),
                        context.CancellationToken), restrictEditing: false, canCancel: true);
                }
                catch (Exception error) when (error is IOException or InvalidDataException or InvalidOperationException or
                    UnauthorizedAccessException or OperationCanceledException)
                {
                    if (session == consoleSession)
                    {
                        console.Model.Append([new("Warning", "Export", UiLanguage.Format("VersionRetentionFailed", error.Message),
                            TimelineId: snapshot.Document.TimelineId, Time: DateTime.Now)]);
                    }
                }
            }
            if (Window.IsVisible && Window.IsEnabled)
            {
                await Choose(Window, UiLanguage.Get("ExportComplete"), target.FullPath, UiLanguage.Get("Ok"));
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (session == consoleSession)
            {
                ReportFailure("Export", error, snapshot.Document.TimelineId);
            }
            throw;
        }
        finally
        {
            exporting = null;
        }
    }
}
