using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class RigAssetIconTests
{
    [AvaloniaFact]
    public void MaskIconUsesItsDataTypeWithoutChangingFiltersOrOverridingCustomIcons()
    {
        var mask = new RigMask(Guid.NewGuid(), Guid.NewGuid());
        var custom = mask with { Id = Guid.NewGuid() };
        var plain = new ProjectResource(Guid.NewGuid(), "Assets/Mask.nvasset",
            JsonSerializer.Serialize(DataAssetDocument.From(new { Value = 1 }, "example.custom")));
        var document = ProjectDocument.CreateDefault("Assets") with
        {
            Resources =
            [
                new(mask.Id, "Assets/Body.nvasset", RigResources.Write(mask)),
                new(custom.Id, "Assets/Custom.nvasset", JsonSerializer.Serialize(DataAssetDocument.From(custom, RigMask.TYPE_ID, "Note"))),
                plain
            ]
        };
        var tree = new AssetTreeView();
        tree.Model.SetContext(document, null);
        var row = tree.Model.Find(mask.Id)!;
        Assert.Equal("RigMask", row.Icon);
        Assert.Equal("DataAsset", row.Type);
        Assert.True(row.Matches("DataAsset"));
        Assert.True(row.Matches("nvasset"));
        Assert.Equal("Note", tree.Model.Find(custom.Id)!.Icon);
        Assert.Equal("DataAsset", tree.Model.Find(plain.Id)!.Icon);
        Assert.Equal(row.Icon, AssetIcons.ProjectFiles(document).Single(item => item.Id == mask.Id).Icon);
    }

    [AvaloniaFact]
    public void AnimationIconsRemainDistinctInListTilesCompactReferencesAndBothPickerPreviews()
    {
        var rig = new RigAsset(Guid.NewGuid(), 100, 100) { Bones = [new(Guid.NewGuid(), "Root", default, 10)] };
        var pose = new RigPose(Guid.NewGuid(), rig.Id, []);
        var motion = new RigAnimation(Guid.NewGuid(), rig.Id, 2, []);
        var state = new RigState(Guid.NewGuid(), "Idle", motion.Id);
        var controller = new RigAnimator(Guid.NewGuid(), rig.Id, 2, [new(Guid.NewGuid(), "Body", state.Id, [state], [])]);
        var mask = new RigMask(Guid.NewGuid(), rig.Id);
        ProjectResource[] resources =
        [
            new(rig.Id, "Assets/Actor.nvrig", JsonSerializer.Serialize(rig)),
            new(pose.Id, "Assets/Actor.nvpose", JsonSerializer.Serialize(pose)),
            new(motion.Id, "Assets/Actor.nvanim", RigResources.Write(motion)),
            new(controller.Id, "Assets/Actor.nvcontroller", RigResources.Write(controller)),
            new(mask.Id, "Assets/Actor.nvasset", RigResources.Write(mask))
        ];
        var tree = new AssetTreeView();
        tree.Model.SetContext(ProjectDocument.CreateDefault("Actor") with { Resources = resources }, null);
        var rows = resources.Select(item => tree.Model.Find(item.Id)!).ToArray();
        Assert.Equal(["Rig", "RigPose", "RigAnimation", "RigAnimator", "RigMask"], rows.Select(row => row.Icon));
        var shapes = rows.Select(row => WorkbenchIcon.PathData(row.Icon)).ToArray();
        Assert.Equal(rows.Length, shapes.Distinct().Count());
        Assert.DoesNotContain(WorkbenchIcon.PathData("DataAsset"), shapes);
        Assert.DoesNotContain(WorkbenchIcon.PathData("VisualScript"), shapes);
        var choices = rows.Select((row, index) => new AssetChoice(index, row.Id, row.Name, "", row.Icon)).ToArray();
        var picker = new AssetSelectionWindow(new(choices, 0));
        var field = new AssetReferencePicker(new() { ItemsSource = rows.Select(row => row.Name).ToArray(), SelectedIndex = 0 },
            UiLanguage.Resource("Rig.Motion"), () => true, (index, _) => choices[index], null, _ => null, _ => true, () => { });
        field.EnablePreview(compact: true, thumbnail: false);
        DockPanel.SetDock(field, Avalonia.Controls.Dock.Top);
        var window = new Window { Width = 640, Height = 640, Content = new DockPanel { Children = { field, tree } } };
        try
        {
            window.Show();
            picker.Show();
            Color[]? previous = null;
            foreach (var variant in new[] { ThemeVariant.Dark, ThemeVariant.Light })
            {
                window.RequestedThemeVariant = picker.RequestedThemeVariant = variant;
                tree.Model.TwoColumns = false;
                Layout();
                var colors = rows.Select(TreeColor).ToArray();
                Assert.Equal(rows.Length, colors.Distinct().Count());
                tree.Model.TwoColumns = true;
                tree.Model.ThumbnailSize = 32;
                tree.Model.Selected = rows[0];
                Layout();
                Assert.Equal(colors, rows.Select(TreeColor));
                for (var i = 0; i < rows.Length; i++)
                {
                    if (previous is not null)
                    {
                        Assert.NotEqual(previous[i], colors[i]);
                    }
                    picker.Options.SelectedIndex = field.Picker.SelectedIndex = i;
                    Layout();
                    var icon = field.FindControl<WorkbenchIcon>("AssetIcon")!;
                    Assert.True(icon.IsEffectivelyVisible);
                    Assert.Equal(rows[i].Icon, icon.Kind);
                    Assert.Equal(colors[i], ColorOf(icon));
                    var previews = picker.GetVisualDescendants().OfType<WorkbenchIcon>()
                        .Where(item => item.Kind == rows[i].Icon && item.IsEffectivelyVisible).ToArray();
                    Assert.Equal(2, previews.Length);
                    Assert.All(previews, item => Assert.Equal(colors[i], ColorOf(item)));
                    var panel = Assert.IsType<Panel>(picker.LargePreview.Parent);
                    var backdrop = Assert.Single(panel.Children.OfType<Border>(), border => border.IsEffectivelyVisible);
                    var background = Assert.IsAssignableFrom<ISolidColorBrush>(backdrop.Background).Color;
                    Assert.True(Contrast(colors[i], background) >= 3);
                }
                previous = colors;
            }
        }
        finally
        {
            picker.Close();
            window.Close();
        }

        void Layout()
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            picker.UpdateLayout();
        }

        Color TreeColor(AssetTreeRow row)
        {
            var icons = tree.Tree.ContainerFromItem(row)!.GetVisualDescendants().OfType<WorkbenchIcon>();
            return ColorOf(Assert.Single(icons, icon => icon.Kind == row.Icon && icon.IsEffectivelyVisible));
        }

        static Color ColorOf(WorkbenchIcon icon) => Assert.IsAssignableFrom<ISolidColorBrush>(icon.Foreground).Color;
    }

    private static double Contrast(Color first, Color second)
    {
        static double Linear(byte value)
        {
            var channel = value / 255d;
            return channel <= .04045 ? channel / 12.92 : Math.Pow((channel + .055) / 1.055, 2.4);
        }

        static double Luminance(Color color) =>
            .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);

        var a = Luminance(first);
        var b = Luminance(second);
        return (Math.Max(a, b) + .05) / (Math.Min(a, b) + .05);
    }
}
