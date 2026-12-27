using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using VisualMusic.Core.Frames;
using VisualMusic.Desktop.Playback;
using VisualMusic.Desktop.Rendering;
using VisualMusic.Desktop.Scenes;
using VisualMusic.Desktop.Timeline;
using VisualMusic.Desktop.Workbench;
using VisualMusic.Media;
using static VisualMusic.Desktop.Studio.StudioUi;

namespace VisualMusic.Desktop.Studio;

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

    private void InitializePlayback()
    {
        var display = new PreviewPanel(transport, preview);
        tracks = new(transport);
        transport.Configure(Document, 0, true);
        transport.ToggleRequested += () => _ = RunAsync(TogglePlayback);
        transport.ImportRequested += () => _ = RunAsync(ImportAsync);
        transport.ScenesRequested += () => _ = RunAsync(EditScenes);
        transport.SeekRequested += Seek;
        Window.SetPanel(WorkbenchPanel.Preview, display);
        Window.SetPanel(WorkbenchPanel.Timeline, tracks);
        Menu("画面", "场景与镜头…", EditScenes);
        Menu("文件", "导出视频…", ExportAsync, Key.E);
        Menu("播放", "播放 / 暂停", TogglePlayback);
        Menu("播放", "回到起点", () =>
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
            var time = player.PositionSeconds + soloOffset - Document.Range.Start;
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
                SelectSolo(null);
                transport.Status = error ?? "";
            }
            UpdatePosition(time);
        };
        Opened += () =>
        {
            position = 0;
            display.Reset();
            transport.Configure(Document, 0, true);
            transport.EmptyPreview = "正在载入画面…";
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

    private async Task EditScenes()
    {
        if (File is not { } file)
        {
            throw new InvalidOperationException("请先保存工程。");
        }
        var window = new SceneEditorWindow(file, position + AnimationStart);
        if (await window.ShowDialog<Core.Projects.SceneDefinition[]?>(Window) is { } scenes)
        {
            Edit(Document with { Scenes = scenes });
        }
    }

    private async Task ReloadAsync()
    {
        if (KeepRunningVersion && pipeline is not null && playbackTimeline == Document.TimelineId)
        {
            transport.Status = CompilationStatus ?? "正在使用上次成功版本";
            return;
        }
        var wasPlaying = player.IsPlaying && playbackTimeline == Document.TimelineId;
        loading?.Cancel();
        loading?.Dispose();
        loading = new();
        var token = loading.Token;
        player.Stop();
        SelectSolo(null);
        resume = false;
        playbackTimer.Stop();
        transport.Playing = false;
        transport.CanPlay = false;
        if (File is not { } file)
        {
            return;
        }
        transport.Status = "正在分析…";
        try
        {
            if (!TryPlaybackFile(file, out var playback, out var status))
            {
                transport.Status = status;
                return;
            }
            var trusted = trust.Allows(playback.Document);
            var loaded = await Task.Run(() => FramePipeline.LoadAsync(playback, token, trusted), token);
            if (token.IsCancellationRequested)
            {
                loaded.Dispose();
                return;
            }
            var previous = pipeline;
            pipeline = loaded;
            playbackTimeline = Document.TimelineId;
            previous?.Dispose();
            transport.Configure(Document, loaded.Duration);
            if (restoreRange is { } view && view.Duration == loaded.Duration)
            {
                transport.Range = view;
            }
            restoreRange = null;
            ShowTracks(loaded);
            transport.EmptyPreview = Document.Assets.Length == 0 &&
                Document.Graph?.Nodes.Any(n => n.Kind is "Code" or "Draw" or "Stage" or "Ring" or "Particles" or "Backdrop") != true
                ? "导入素材以预览画面" : "";
            lastFrame = -1;
            transport.Status = Document.MasterId is null && Document.Assets.Length > 0 ? "请选择主音轨" : "";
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
        catch (OperationCanceledException)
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
    }

    private Task TogglePlayback()
    {
        if (pipeline is null || !transport.CanPlay && transport.SoloId is null)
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
            if (transport.SoloId is { } id && File is { } file && Document.Assets.FirstOrDefault(a => a.Id == id) is { } solo)
            {
                player.Play(VisualMusic.Application.Projects.AssetCatalog.Resolve(file, solo), Math.Max(0, position + Document.Range.Start - soloOffset));
            }
            else
            {
                transport.Status = "";
                player.Play(pipeline.MasterPath, position + Document.Range.Start);
            }
            transport.Playing = true;
            playbackTimer.Start();
        }
        return Task.CompletedTask;
    }

    private void Seek(double time)
    {
        if (player.IsPlaying)
        {
            player.Seek(Math.Max(0, time + Document.Range.Start - soloOffset));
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
        transport.Beat = current.Score?.PositionAt(position + AnimationStart) is { } beat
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
            try
            {
                var render = await request.Pipeline.EvaluateAsync(request.Frame, request.Token);
                if (!request.Token.IsCancellationRequested && (player.IsPlaying || request.Frame.FrameIndex == lastFrame))
                {
                    preview.Present(request.Pipeline.Size, (canvas, _) =>
                    {
                        try
                        {
                            render(canvas);
                        }
                        catch (Exception error)
                        {
                            Dispatcher.UIThread.Post(() => transport.Status = error.Message);
                        }
                    });
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                transport.Status = ex.Message;
            }
        }
        presenting = false;
    }

    private async Task ExportAsync()
    {
        await FlushScriptAsync();
        if (pendingRefresh)
        {
            throw new InvalidOperationException("工程资产有外部改动，请先刷新再导出。");
        }
        if (code.HasUnappliedChanges || CompilationStatus is not null)
        {
            throw new InvalidOperationException("请先保存并修复脚本中的错误，再导出视频。");
        }
        if (!trust.Allows(Document))
        {
            throw new InvalidOperationException("请检查节点源码并通过「代码」菜单允许本次运行。");
        }
        if (File is not { } file)
        {
            throw new InvalidOperationException("请先保存工程。");
        }
        var picked = await Window.StorageProvider.SaveFilePickerAsync(new()
        {
            Title = "导出视频", DefaultExtension = "mp4", SuggestedFileName = file.Document.TimelineName + ".mp4",
            FileTypeChoices = [new("MP4") { Patterns = ["*.mp4"] }]
        });
        if (picked?.TryGetLocalPath() is not { } path)
        {
            return;
        }

        var replace = System.IO.File.Exists(path);
        if (replace && await Choose(Window, "确认替换", $"成功导出后将替换 {path}", "替换", "取消") != 1)
        {
            return;
        }
        var settings = file.Document.Export;
        var codec = new ComboBox { ItemsSource = new[] { "H.264", "HEVC" }, SelectedIndex = settings.Hevc ? 1 : 0 };
        var accelerated = new CheckBox { Content = "优先使用硬件编码", IsChecked = settings.PreferHardware };
        var copy = new CheckBox { Content = "主轨兼容时直接封装 AAC，否则转码", IsChecked = settings.CopyCompatibleAudio };
        var buttons = Row();
        var options = Dialog("导出设置", Column(Label($"{model.CanvasSizeText}    {model.FrameRateText}    MP4", 16),
            Label($"主音轨   {file.Document.Assets.FirstOrDefault(a => a.Id == file.Document.MasterId)?.Name}"),
            Row(Label("视频编码"), codec), accelerated, copy, buttons));
        buttons.Children.Add(Button("开始导出", () => options.Close(true), true));
        buttons.Children.Add(Button("取消", options.Close));
        if (!await options.ShowDialog<bool>(Window))
        {
            return;
        }
        var snapshot = file with { Document = file.Document with
        {
            Export = new(codec.SelectedIndex == 1, accelerated.IsChecked == true, copy.IsChecked == true)
        } };
        if (file == File && !Equals(settings, snapshot.Document.Export))
        {
            Edit(snapshot.Document);
        }

        using var cancel = new CancellationTokenSource();
        exporting = cancel;
        var bar = new ProgressBar { Minimum = 0, Maximum = 1 };
        var status = Label("正在准备…");
        var dialog = Dialog("导出视频", Column(status, bar, Button("取消", cancel.Cancel)));
        dialog.Closing += (_, _) => cancel.Cancel();
        dialog.Show(Window);
        var progress = new Progress<double>(fraction =>
        {
            bar.Value = fraction;
            status.Text = $"正在导出   {fraction:P0}";
        });
        try
        {
            await Task.Run(() => VideoExport.RunAsync(snapshot, path, cancel.Token, progress, trusted: true, overwrite: replace));
            await Choose(Window, "已导出视频", path, "确定");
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
