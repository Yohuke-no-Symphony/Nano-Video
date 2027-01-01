using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class ComponentImageReferenceTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ImageInputFiltersThePickerAndRejectsVideoDropsAndDirectAssignments(bool previouslyVideo)
    {
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Backdrop", """
            using System;
            using NanoVideo.Core.Frames;
            using NanoVideo.Core.Scripting;
            using NanoVideo.Scripting;

            [AddComponentMenu("Layers/Backdrop")]
            public sealed class Backdrop
            {
                [Input("cover", "Cover", ObjectKind = ComponentObjectKind.Image)]
                public Guid Cover { get; set; }

                [Output("assigned", "Assigned")]
                public double Assigned { get; private set; }

                public void Evaluate(FrameContext frame, ComponentInputs inputs)
                {
                    Assigned = Cover == Guid.Empty ? 0 : 1;
                }
            }
            """, []) { Path = "Assets/Backdrop.cs" };
        var root = Directory.CreateTempSubdirectory("nv-image-input-");
        try
        {
            var image = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, Path.Combine(root.FullName, "cover.png"));
            var video = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, Path.Combine(root.FullName, "cover.mkv"));
            var component = new ScriptComponent(Guid.NewGuid(), script.Id)
            {
                Objects = previouslyVideo ? new() { ["cover"] = video.Id } : []
            };
            var track = new Track(Guid.NewGuid(), "Layer", TrackKind.Standard) { Components = [component] };
            using var bitmap = new SKBitmap(8, 8);
            bitmap.Erase(SKColors.Blue);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(image.Path, data.ToArray());
            await InspectorFixtures.MakeVideo(video.Path, false, TestContext.Current.CancellationToken);
            await using var app = new McpStudioFixture(new ProjectDocument("Cover", 160, 90, new(30))
            {
                Assets = [image, video], Scripts = [script], Sequence = new() { Tracks = [track] }
            });
            var studio = app.Studio;
            var schema = Assert.Single(studio.CurrentComponents);
            Assert.Equal(ComponentObjectKind.Image, Assert.Single(schema.InspectorInputs).ObjectKind);
            var window = studio.Window;
            var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var tree = Assert.IsType<AssetTreeView>(tools[WorkbenchPanel.Assets]);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor.Select(new(track.Id));
            window.ShowPanel(WorkbenchPanel.Properties);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var picker = window.GetVisualDescendants().OfType<AssetReferencePicker>()
                .Single(field => field.Picker.Name == "ComponentObject");
            DragDropEffects Drop(Guid id)
            {
                using var transfer = new DataTransfer();
                transfer.Add(DataTransferItem.Create(AssetTreeView.RowFormat, tree.Model.Find(id)!));
                var args = new DragEventArgs(DragDrop.DropEvent, transfer, picker, default, KeyModifiers.None);
                picker.RaiseEvent(args);
                return args.DragEffects;
            }

            var before = studio.Document;
            Assert.Equal(DragDropEffects.None, Drop(video.Id));
            Assert.Throws<InvalidOperationException>(() => studio.SetReference(before, component.Id, "Objects.cover", video.Id));
            picker.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "BrowseAsset")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(window.OwnedWindows.OfType<AssetSelectionWindow>());
            var choices = Assert.IsType<AssetSelectionViewModel>(dialog.DataContext).Matches;
            Assert.Equal([image.Id, null], choices.Select(choice => choice.Id));
            Assert.Equal(AssetChoiceKind.Clear, choices[^1].Kind);
            dialog.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.Same(before, studio.Document);
            Assert.Equal(previouslyVideo ? -1 : 0, picker.Picker.SelectedIndex);
            if (previouslyVideo)
            {
                Assert.Equal(UiLanguage.Format("ScriptObjectTypeMismatch", "Cover"), picker.Picker.PlaceholderText);
                Assert.Equal(video.Id, studio.Document.Sequence.Tracks.Single().Components.Single().Objects["cover"]);
            }
            Assert.Equal(DragDropEffects.Copy, Drop(image.Id));
            Assert.Equal(image.Id, studio.Document.Sequence.Tracks.Single().Components.Single().Objects["cover"]);
        }
        finally
        {
            root.Delete(true);
        }
    }
}
