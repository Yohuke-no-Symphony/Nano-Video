using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Rendering;

namespace NanoVideo.Desktop.Studio;

internal sealed class MaterialRecoveryRow : UserControl
{
    public MaterialRecoveryRow(MaterialSetting setting, ShaderProperty[] candidates, bool referenced, Action<string?> change)
    {
        string TypeName() => setting.Kind switch
        {
            MaterialSettingKind.Texture => UiLanguage.Get("MaterialUnmatchedTexture"),
            MaterialSettingKind.Sampler => UiLanguage.Get("MaterialUnmatchedSampler"),
            MaterialSettingKind.Gradient => UiLanguage.Get("MaterialUnmatchedGradient"),
            MaterialSettingKind.Curve => UiLanguage.Get("MaterialUnmatchedCurve"),
            _ => setting.Components switch
            {
                null => UiLanguage.Get("DriverManage"),
                1 => "float",
                var count => $"float{count}"
            }
        };
        var title = InspectorRow.Description(new UiLabel(() => UiLanguage.Format("MaterialUnmatchedType", setting.Name, TypeName())));
        UiLanguage.Bind(title, AutomationProperties.NameProperty,
            () => $"{UiLanguage.Get("MaterialUnmatchedName")} · {setting.Name} · {TypeName()}");
        var body = new StackPanel { Spacing = 3, Children = { title } };
        var fields = new Grid { ColumnDefinitions = new("*,Auto,Auto"), ColumnSpacing = 3 };
        body.Children.Add(fields);
        if (referenced || candidates.Length == 0)
        {
            fields.Children.Add(StudioUi.Label(UiLanguage.Resource(referenced
                ? "MaterialRebindInUse" : "MaterialRebindUnavailable"), 11));
        }
        else
        {
            var destination = new ComboBox
            {
                Name = "MaterialRebindTarget", Tag = setting.Name, HorizontalAlignment = HorizontalAlignment.Stretch,
                ItemsSource = candidates.Select(p => p.Title == p.Name ? p.Name : $"{p.Title} · {p.Name}").ToArray(),
                SelectedIndex = 0, FontSize = 12
            };
            UiLanguage.Bind(destination, AutomationProperties.NameProperty,
                () => $"{UiLanguage.Get("MaterialRebind")} · {setting.Name}");
            var move = WorkbenchIcon.Button("Relink", "MaterialRebind", () =>
            {
                if (destination.SelectedIndex >= 0)
                {
                    change(candidates[destination.SelectedIndex].Name);
                }
            });
            move.Name = "MaterialRebind";
            move.Tag = setting.Name;
            Grid.SetColumn(move, 1);
            fields.Children.Add(destination);
            fields.Children.Add(move);
        }
        var remove = WorkbenchIcon.Button("Trash", "MaterialRemoveSaved", () =>
        {
            if (!referenced)
            {
                change(null);
            }
        });
        remove.Name = "MaterialRemoveSaved";
        remove.Tag = setting.Name;
        remove.IsEnabled = !referenced;
        Grid.SetColumn(remove, 2);
        fields.Children.Add(remove);
        Content = body;
    }
}
