using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using NanoVideo.Application.Projects;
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
