using NanoVideo.Pipeline;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Export;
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
    private readonly PlaybackFrames playbackFrames = new();
    private readonly PreviewScheduler scheduler = new();
    private Task audioStopped = Task.CompletedTask;
    private long? pauseGeneration;
    internal Task PauseCompletion { get; private set; } = Task.CompletedTask;
    private bool priming;
    private FramePipeline? pipeline;
    private CancellationTokenSource? frameLifetime;
    private StudioTaskHandle? loading;
    private StudioTaskHandle? exporting;
    // The render thread reads this value atomically via Volatile.Read(ref double).
    private double position;
    private bool scrubbing;
    private CancellationTokenSource? seeking;
    private readonly DispatcherTimer seekHint = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private bool resume;
    private bool waitingForFirstFrame;
    private (ScriptVersion Version, bool Fallback)? reportedCompilation;

    private void InitializePlayback()
    {
        seekHint.Tick += (_, _) =>
        {
            seekHint.Stop();
            transport.RebuildingFrame = frameLifetime is not null && !transport.Playing && presenting;
        };
        transport.Audio.OutputChanged += volume => player.Volume = volume;
        transport.Audio.Volume = host.WindowState.PreviewVolume;
        transport.Audio.VolumeChanged += volume => host.WindowState.PreviewVolume = volume;
        var display = new PreviewPanel(transport, preview);
        tracks = new(transport);
        transport.Configure(Document, 0, true);
        transport.ToggleRequested += () => _ = RunAsync(TogglePlayback);
        transport.ImportRequested += () => _ = RunAsync(ImportAsync);
        transport.RetryPreviewRequested += () =>
        {
            previewFailure = null;
            _ = ReloadAsync();
        };
        transport.SeekRequested += Seek;
        transport.PauseAtFrameRequested += PauseAt;
        transport.QualityRequested += value => _ = RunAsync(() =>
        {
            host.Configure(host.Settings with { PreviewQuality = value.ToString() });
            return Task.CompletedTask;
        });
        transport.PreviewFrameRateRequested += value => _ = RunAsync(() =>
        {
            host.Configure(host.Settings with { PreviewFrameRate = value });
            return Task.CompletedTask;
        });
        transport.QualityChanged += RefreshPreviewSettings;
        transport.PreviewFrameRateChanged += RefreshPreviewSettings;
        transport.BeatSourceChanged += UpdateBeat;
        Window.SetPanel(WorkbenchPanel.Toolbar, new LayerToolbar(transport));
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
            scheduler.Invalidate();
            resume = transport.Playing;
            priming = false;
            audioStopped = player.PauseAsync();
            playbackTimer.Stop();
            transport.Playing = false;
        };
        transport.ScrubFinished += () =>
        {
            scrubbing = false;
            if (!resume && activeScrub.HasValue && scheduler.Pending is not null)
            {
                // Prioritize the release target and preserve completed simulation steps.
                seeking?.Cancel();
            }
            // The scheduler also compares fidelity, so releasing on the same frame can retire a proxy.
            if (resume)
            {
                _ = RunAsync(() => TogglePlayback(resumeScrub: true));
            }
            else if (frameLifetime is not null)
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
                if (player.Error is { Length: > 0 } error)
                {
                    LogEditorMessage("Error", "Preview", error, timelineId: Document.TimelineId);
                }
            }
            UpdatePosition(time, transport.Playing);
        };
        Opened += () =>
        {
            reportedCompilation = null;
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
        if (dragDocument is null && pipeline.CanKeepPreview(snapshot))
        {
            return true;
        }
        if (!pipeline.TryUpdateVisuals(snapshot, dragDocument is not null))
        {
            return false;
        }
        ClearPreparedPreview();
        if (dragDocument is null)
        {
            previewGeneration++;
        }
        scheduler.Invalidate();
        UpdatePosition(position, transport.Playing);
        return true;
    }

    private void CancelPreview()
    {
        // Frame evaluation and decoder callbacks outlive the load task.
        frameLifetime?.Cancel();
        frameLifetime?.Dispose();
        frameLifetime = null;
        scheduler.Reset();
        ClearPreparedPreview();
        playbackFrames.Clear();
        priming = false;
        scrubbing = false;
        transport.PreviewDivisor = 1;
        loading?.RequestCancel();
        loading = null;
        transport.SetAnalysis(null);
        transport.CanRetryPreview = false;
    }

    private async Task ReloadAsync()
    {
        if (compiling is not null)
        {
            return;
        }
        // A single failed build can survive many edits and preview reloads.
        if (previewFailure is null && currentVersion is { } failed && CompilationStatus is { } message)
        {
            var fallback = KeepRunningVersion;
            if (reportedCompilation is not { } previous || !ReferenceEquals(previous.Version, failed) || previous.Fallback != fallback)
            {
                reportedCompilation = (failed, fallback);
                LogEditorMessage(fallback ? "Warning" : "Error", "Script", message, timelineId: Document.TimelineId);
            }
        }
        else
        {
            reportedCompilation = null;
        }
        // A load in progress owns the next pipeline, even while the previous frame remains visible.
        if (KeepRunningVersion && pipeline is not null && playbackTimeline == Document.TimelineId &&
            loading is not { Completion.IsCompleted: false })
        {
            return;
        }
        var wasPlaying = (player.IsPlaying || priming) && playbackTimeline == Document.TimelineId;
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
                    transport.SetPreviewHint("Tasks.Cancelled");
                    transport.CanRetryPreview = true;
                }
                else
                {
                    ReportFailure("Preview", ex, Document.TimelineId);
                    transport.EmptyPreview = ex.Message;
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
        var scriptBuild = InspectorVersion?.Build;
        var candidate = trust.IsTrusted && !HasBlockingError && currentVersion is { Success: true } version &&
            !ReferenceEquals(workingVersion, version) && RequiresFirstFrame(version, playback.Document) ? version : null;
        context.ReportProgress(new("Analyzing"));
        FramePipeline? loaded = null;
        var session = consoleSession;
        var fontWarnings = new System.Collections.Concurrent.ConcurrentDictionary<(bool, Guid, int, int?), byte>();
        Action activatePings;
        try
        {
            loaded = await Task.Run(() => FramePipeline.LoadAsync(playback, token, trusted, progress, mode,
                (source, backend, reason) => Dispatcher.UIThread.Post(() =>
                {
                    if (!lifetime.IsCancellationRequested)
                    {
                        previewBackends[source] = MediaTaskProgress.BackendText(UiLanguage.Get("DecoderBackend"), backend, source, reason);
                        ToolTip.SetTip(preview, string.Join(Environment.NewLine, previewBackends.Values));
                    }
                }), fontIssue: issue =>
                {
                    if (!lifetime.IsCancellationRequested &&
                        fontWarnings.TryAdd((issue.IsStyle, issue.AssetId, issue.FaceIndex, issue.Codepoint), 0))
                    {
                        consolePending.Writer.TryWrite((session, new("Warning", "Preview", issue.Message,
                            TimelineId: playback.Document.TimelineId, Time: DateTime.Now)));
                    }
                }, scriptBuild: scriptBuild, preparePreviewFonts: true), token);
            lifetime.ThrowIfCancellationRequested();
            loaded.ScriptLogged += LogSink("Preview");
            activatePings = ObserveAssetPings(loaded, lifetime);
            if (candidate is not null && loaded.Duration > 0)
            {
                var fps = playback.Document.FrameRate;
                var cadence = PreviewCadence.Create(fps, wasPlaying ? transport.PreviewFrameRate : 0,
                    playback.Document.Range.Start, loaded.Duration);
                var frame = new FrameContext(cadence.SourceFrame(cadence.SlotAt(position)), fps);
                var profile = new PreviewRender { Exact = true };
                var picture = await Task.Run(() => loaded.RecordCandidateAsync(frame, token, profile), token);
                if (wasPlaying || lifetime.IsCancellationRequested || token.IsCancellationRequested)
                {
                    picture.Dispose();
                }
                else
                {
                    ClearPreparedPreview();
                    preparedPreview = (loaded, frame, picture, profile);
                }
                lifetime.ThrowIfCancellationRequested();
                token.ThrowIfCancellationRequested();
            }
            context.EnterCommit();
        }
        catch (Exception failure)
        {
            loaded?.Dispose();
            if (candidate is null || failure is OperationCanceledException || lifetime.IsCancellationRequested ||
                token.IsCancellationRequested || !RejectCandidate(playback, candidate, failure))
            {
                throw;
            }
            if (pipeline is null || playbackTimeline != Document.TimelineId)
            {
                await LoadPreviewAsync(playback with { Document = FallbackDocument(playback.Document) },
                    wasPlaying, lifetime, context);
                return;
            }
            context.EnterCommit();
            transport.CanPlay = pipeline.Duration > 0;
            transport.CanRetryPreview = true;
            scheduler.Invalidate();
            if (wasPlaying)
            {
                await TogglePlayback();
            }
            else
            {
                UpdatePosition(position);
            }
            return;
        }
        var previous = pipeline;
        pipeline = loaded;
        activatePings();
        if (candidate is not null && trust.IsTrusted && ReferenceEquals(currentVersion, candidate))
        {
            RememberVersion(playback, candidate);
        }
        ToolTip.SetTip(preview, null);
        playbackTimeline = Document.TimelineId;
        previous?.Dispose();
        transport.Configure(Document, loaded.Duration, beatSources: loaded.BeatTracks);
        var savedRange = restoreRange;
        restoreRange = null;
        ShowTracks(loaded);
        var empty = loaded.Duration <= 0;
        transport.CanPlay = !empty;
        waitingForFirstFrame &= !empty;
        transport.SetAnalysis(null);
        transport.SetPreviewHint(empty ? "ImportForPreview" : waitingForFirstFrame ? "PreparingFrame" : null);
        scheduler.Invalidate();
        if (wasPlaying && transport.CanPlay)
        {
            await TogglePlayback();
        }
        else
        {
            UpdatePosition(position);
            // A parent view may have been scrolled away from its playhead deliberately.
            if (savedRange is { } view && view.Duration == loaded.Duration &&
                view.ContentDuration == transport.Range.ContentDuration)
            {
                transport.Range = view;
            }
        }
    }

    private Task TogglePlayback() => TogglePlayback(resumeScrub: false);

    private Task TogglePlayback(bool resumeScrub)
    {
        if (pipeline is null || !transport.CanPlay)
        {
            return Task.CompletedTask;
        }
        if (transport.Playing)
        {
            PauseCompletion = PausePlaybackAsync();
            return PauseCompletion;
        }
        SourceMonitor.Pause();
        // Prepare a short window before starting the device clock so startup costs do not delay the entire playback.
        priming = true;
        transport.Playing = true;
        if (pauseGeneration == previewGeneration)
        {
            // A second toggle arrived before the device reported its exact stop point.
            return PauseCompletion;
        }
        UpdatePosition(position >= pipeline.Duration ? 0 : position, true, resumeScrub: resumeScrub);
        return Task.CompletedTask;
    }

    private void PauseAt(VideoTime target)
    {
        playbackTimer.Stop();
        audioStopped = player.PauseAsync();
        priming = false;
        transport.Playing = false;
        UpdatePosition(target);
    }

    private async Task PausePlaybackAsync()
    {
        if (priming)
        {
            PauseAt(position);
            return;
        }
        playbackTimer.Stop();
        var lifetime = frameLifetime;
        var generation = ++previewGeneration;
        scheduler.Invalidate();
        pauseGeneration = generation;
        transport.Playing = false;
        audioStopped = player.PauseAsync();
        try
        {
            await audioStopped;
            if (generation == previewGeneration && lifetime is not null && lifetime == frameLifetime && !closing)
            {
                // A new seek or project owns its own position. An immediate resume uses the final hardware clock.
                UpdatePosition(player.PositionSeconds - Document.Range.Start, priming);
            }
        }
        finally
        {
            if (pauseGeneration == generation)
            {
                pauseGeneration = null;
            }
        }
    }

    // Switching audio owners must finish shutting down the old output before another one starts.
    private void PauseTimeline()
    {
        playbackTimer.Stop();
        player.Pause();
        VideoTime stopped = priming ? position : player.PositionSeconds - Document.Range.Start;
        priming = false;
        transport.Playing = false;
        UpdatePosition(stopped);
    }

    private void Seek(VideoTime time)
    {
        if (player.IsPlaying || priming)
        {
            if (!priming)
            {
                player.Seek(Math.Max(0, time + Document.Range.Start));
            }
            previewGeneration++;
            scheduler.Invalidate();
        }
        UpdatePosition(time, transport.Playing);
    }

    private void UpdateBeat()
    {
        transport.Beat = pipeline?.BeatAt(position + Document.Range.Start, transport.BeatTrackId) is { } beat
            ? $"{beat.Bar}.{beat.Beat}    {beat.Numerator}/{beat.Denominator}    {beat.Bpm:0.##} BPM" : "";
    }

    private async Task ExportAsync()
    {
        if (exporting is not null)
        {
            return;
        }
        await FlushScriptAsync();
        await compilation;
        await importing;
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
        PauseTimeline();
        using var retained = version is null ? null : await new ProjectVersions(file).OpenAsync(version);
        var source = retained?.File ?? file;
        if (source.Document.TimelineId != file.Document.TimelineId || !trust.Allows(source.Document))
        {
            throw new InvalidOperationException(UiLanguage.Get("ExportTrustScripts"));
        }
        var dialog = new ExportWindow(source, file.DirectoryPath, OutputTrusted, position + Document.Range.Start);
        try
        {
            if (!await dialog.ShowDialog<bool>(Window))
            {
                return;
            }
        }
        finally
        {
            await dialog.FinishPreviewAsync();
        }

        var target = dialog.Target!;
        var replace = target.Exists;
        if (replace && await Choose(Window, UiLanguage.Get("ConfirmReplace"), UiLanguage.Format("ReplaceVideoPrompt", target.FullPath),
            UiLanguage.Get("Replace"), UiLanguage.Get("Cancel")) != 1)
        {
            return;
        }
        CheckVariantFile(file);
        if (!trust.Allows(file.Document) || !trust.Allows(source.Document))
        {
            throw new InvalidOperationException(UiLanguage.Get("ExportTrustScripts"));
        }
        await ExportSnapshotAsync(file, target, replace, version, dialog.Settings);
    }

    internal Task ExportSnapshotAsync(ProjectFile snapshot, string path, bool replace, string? versionId = null) =>
        ExportSnapshotAsync(snapshot, new ExportTarget(path), replace, versionId);

    private async Task ExportSnapshotAsync(ProjectFile snapshot, ExportTarget target, bool replace, string? versionId = null,
        VideoExportSettings? settings = null)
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
            output.CheckBeforeStart, settings));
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
                        FlushConsole(new("Warning", "Export", UiLanguage.Format("VersionRetentionFailed", error.Message),
                            TimelineId: snapshot.Document.TimelineId, Time: DateTime.Now));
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
