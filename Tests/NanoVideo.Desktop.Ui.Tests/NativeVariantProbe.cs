using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Compositions;
using NanoVideo.Desktop.Variants;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

internal static class NativeVariantProbe
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length != 1)
        {
            Console.Error.WriteLine("Specify the screenshot directory.");
            return 2;
        }
        var output = Path.GetFullPath(args[0]);
        Directory.CreateDirectory(output);
        var root = Directory.CreateTempSubdirectory("nv-native-variant-");
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(80));
        var exit = 1;
        try
        {
            var (file, update) = VariantReviewProject.CreateAsync(root.FullName).GetAwaiter().GetResult();
            var placement = VariantReviewProject.CreateAsync(Path.Combine(root.FullName, "position"), insert: true).GetAwaiter().GetResult();
            AppBuilder.Configure<App>().UsePlatformDetect().SetupWithoutStarting();
            Dispatcher.UIThread.Post(async () =>
            {
                try
                {
                    foreach (var language in new[] { "zh-CN", "en-US", "ja-JP" })
                    {
                        UiLanguage.Use(language);
                        await Capture(file, update, output, language, stop.Token);
                        await CaptureResources(file.Document, output, language, stop.Token);
                    }
                    UiLanguage.Use("zh-CN");
                    await Capture(placement.File, placement.Update, output, "position", stop.Token);
                    await CaptureOutput(file, output, stop.Token);
                    exit = 0;
                }
                catch (Exception error)
                {
                    Console.Error.WriteLine(error);
                }
                finally
                {
                    stop.Cancel();
                }
            });
            Dispatcher.UIThread.MainLoop(stop.Token);
            return exit;
        }
        finally
        {
            root.Delete(true);
        }
    }

    private static async Task CaptureResources(ProjectDocument document, string output, string name, CancellationToken token)
    {
        var track = document.Sequence.Tracks[0];
        var instance = track.Clips[0];
        var graph = new GraphAsset(Guid.NewGuid(), "色彩校正", new([], [])) { Kind = GraphKind.Filter, Path = "Assets/色彩校正.nvgraph" };
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Assets/巡演标志.png", false);
        var layer = new Clip(Guid.NewGuid(), "标志", ClipKind.Image, 0, 8)
        {
            AssetId = asset.Id, Effects = [new(Guid.NewGuid(), graph.Id)]
        };
        var logo = new Track(Guid.NewGuid(), "图形", TrackKind.Standard) { Clips = [layer] };
        var current = document with
        {
            Graphs = [graph], Assets = [asset],
            Timelines = document.Timelines.Select(t => t.Id != instance.CompositionId ? t :
                t with { Sequence = t.Sequence with { Tracks = [logo, .. t.Sequence.Tracks] } }).ToArray()
        };
        foreach (var copy in new[] { false, true })
        {
            var model = new CompositionResourceViewModel(current, [instance.Id], track.Id, copy ? instance.Id : null, "Assets");
            var window = new CompositionResourceWindow(model);
            try
            {
                window.Show();
                await model.Ready.WaitAsync(token);
                if (!model.CanCreate)
                {
                    throw new InvalidOperationException(model.Message);
                }
                await Task.Delay(150, token);
                var mode = copy ? "detach" : "extract";
                Save(window, output, $"{mode}-{name}");
                if (copy)
                {
                    model.Deep = true;
                    await model.Ready.WaitAsync(token);
                    if (!model.CanCreate || model.Plan?.CreatedFiles.Length != 2)
                    {
                        throw new InvalidOperationException(model.Message);
                    }
                    window.Width = 388;
                    await Task.Delay(150, token);
                    Save(window, output, $"{mode}-{name}-deep");
                }
            }
            finally
            {
                window.Close();
            }
        }
    }

    private static async Task Capture(ProjectFile file, CompositionUpdate update, string output, string name, CancellationToken token)
    {
        var window = new VariantUpdateWindow(file, update, 1.5, false);
        try
        {
            window.Show();
            await window.Model.PreviewReady.WaitAsync(token);
            await Task.Delay(220, token);
            if (window.Model.Before is null || window.Model.After is null || window.Model.CanApply)
            {
                throw new InvalidOperationException(window.Model.Message);
            }
            Save(window, output, name);
            window.Width = 700;
            window.Height = 528;
            await Task.Delay(240, token);
            Save(window, output, name + "-narrow");
            window.Model.ChooseCommand.Execute(name == "position" ? VariantChoice.PlaceAfter : VariantChoice.Source);
            await window.Model.PreviewReady.WaitAsync(token);
            if (!window.Model.CanApply || window.Model.HasMessage)
            {
                throw new InvalidOperationException(window.Model.Message);
            }
            await Task.Delay(120, token);
            Save(window, output, name + "-resolved");
        }
        finally
        {
            window.Close();
            await window.Cleanup;
        }
    }

    private static async Task CaptureOutput(ProjectFile file, string output, CancellationToken token)
    {
        var versions = new ProjectVersions(file);
        var result = await CompositionVariants.RefreshOutputAsync(file, token);
        var version = await versions.SaveAsync(ProjectVersions.OutputReference(file.Document.TimelineId), token: token);
        foreach (var language in new[] { "en-US", "ja-JP", "zh-CN" })
        {
            UiLanguage.Use(language);
            var model = await OutputVersionViewModel.InspectAsync(file, result, true, false, token);
            if (!model.CanExport || !model.CanResolve || model.VersionId != version.Id)
            {
                throw new InvalidOperationException(model.Description);
            }
            var window = new OutputVersionWindow(model);
            try
            {
                window.Show();
                await Task.Delay(220, token);
                Save(window, output, $"output-{language}");
                window.Width = window.MinWidth;
                window.GetVisualDescendants().OfType<Expander>().Single().IsExpanded = true;
                await Task.Delay(180, token);
                Save(window, output, $"output-narrow-{language}");
            }
            finally
            {
                window.Close();
            }
        }
    }

    private static void Save(Window window, string directory, string name)
    {
        window.UpdateLayout();
        using var capture = new RenderTargetBitmap(PixelSize.FromSize(window.Bounds.Size, 1));
        capture.Render(window);
        using var stream = File.Create(Path.Combine(directory, $"p5-variant-update-{name}.png"));
        capture.Save(stream, PngBitmapEncoderOptions.Default);
    }
}
