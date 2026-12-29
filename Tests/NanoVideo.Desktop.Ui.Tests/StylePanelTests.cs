using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class StylePanelTests
{
    [Fact]
    public void OpenTypeNamesIncludeLocalizedFamiliesAndIgnoreInvalidOffsetsAndSubfamilies()
    {
        byte[] nameTable =
        [
            0, 0, 0, 4, 0, 54,
            0, 3, 0, 1, 4, 9, 0, 1, 0, 6, 0, 0,
            0, 3, 0, 1, 8, 4, 0, 16, 0, 4, 0, 6,
            0, 0, 0, 4, 0, 0, 0, 2, 0, 8, 0, 10,
            0, 0, 0, 4, 0, 0, 0, 21, 0, 4, 255, 255,
            .. System.Text.Encoding.BigEndianUnicode.GetBytes("Sky天空Bold")
        ];
        Assert.Equal(["Sky", "天空"], FontFamilyIndex.Decode(nameTable));
        Assert.Empty(FontFamilyIndex.Decode(nameTable[..12]));
    }

    [AvaloniaFact]
    public async Task EditSelectionLinkCopyAndUndoAMultiClipChange()
    {
        var root = Directory.CreateTempSubdirectory("nv-styles-");
        var window = App.CreateMainWindow();
        StudioController studio = new(window, new(root.FullName));
        var project = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Styles"));
        try
        {
            studio.Attach(project);
            window.Show();
            var tools = window.Workbench.Tools.ToDictionary(tool => tool.Panel, tool => tool.Body.Content);
            var timeline = Assert.IsType<TimelinePanel>(tools[WorkbenchPanel.Timeline]);
            var editor = Assert.IsType<PlaybackViewModel>(timeline.DataContext).Editor;
            var panel = Assert.IsAssignableFrom<Control>(tools[WorkbenchPanel.Styles]);
            window.ShowPanel(WorkbenchPanel.Styles);
            TextLayer Read(Guid? id) => studio.Document.Sequence.Tracks.SelectMany(t => t.Clips).Single(c => c.Id == id).Text!;
            void Format(string label)
            {
                using var capture = window.CaptureRenderedFrame();
                panel.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, label)).Command!.Execute(null);
            }

            editor.InsertLayer(ClipKind.Text);
            var first = editor.Selection;
            editor.ChangeText(first.ClipId!.Value, "A👩‍💻B");
            using var draw = window.CaptureRenderedFrame();
            var content = panel.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "StyleContent");
            Assert.True(content.Focus());
            content.SelectionStart = 1;
            content.SelectionEnd = 6;
            Format("B");
            var selection = Read(first.ClipId);
            Assert.False(selection.Bold);
            var run = Assert.Single(selection.Runs);
            Assert.Equal((1, 6), (run.Start, run.End));
            Assert.True(run.Style.Bold);

            editor.Select(default);
            editor.Select(first);
            await studio.ResourceCommandAsync("NewStyle", null);
            var asset = Assert.Single(studio.Document.Resources, r => r.Extension == ".nvstyle");
            await studio.ResourceCommandAsync("Link", asset.Id);
            Assert.Equal(asset.Id, Read(first.ClipId).StyleId);
            Format("I");
            Assert.Contains("Italic", Read(first.ClipId).Overrides);
            Assert.Single(Read(first.ClipId).Runs);
            editor.InsertLayer(ClipKind.Text);
            var second = editor.Selection;
            await studio.ResourceCommandAsync("Apply", asset.Id);
            Assert.Null(Read(second.ClipId).StyleId);
            Assert.False(Read(second.ClipId).Italic);
            editor.Select(first, extend: true);
            Assert.Equal(2, editor.SelectedClips.Count);
            Format("I –");
            Assert.True(Read(first.ClipId).Italic);
            Assert.True(Read(second.ClipId).Italic);
            await Assert.IsAssignableFrom<IAsyncRelayCommand>(window.Commands.Single(c => c.Id == "Undo").Command)
                .ExecuteAsync(null);
            Assert.True(Read(first.ClipId).Italic);
            Assert.False(Read(second.ClipId).Italic);
            Assert.Single(Read(first.ClipId).Runs);
            Assert.Equal("A👩‍💻B", Read(first.ClipId).Content);
        }
        finally
        {
            studio.Attach(project);
            window.Close();
            root.Delete(true);
        }
    }
}
