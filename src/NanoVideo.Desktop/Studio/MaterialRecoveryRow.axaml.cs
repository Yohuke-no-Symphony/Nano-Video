using Avalonia.Automation;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Rendering;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class MaterialRecoveryRow : UserControl
{
    public MaterialRecoveryRow(MaterialSetting setting, ShaderProperty[] candidates, bool referenced, Action<string?> change)
    {
        InitializeComponent();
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
        UiLanguage.Bind(Title, TextBlock.TextProperty, () => UiLanguage.Format("MaterialUnmatchedType", setting.Name, TypeName()));
        UiLanguage.Bind(Title, AutomationProperties.NameProperty,
            () => $"{UiLanguage.Get("MaterialUnmatchedName")} · {setting.Name} · {TypeName()}");
        if (referenced || candidates.Length == 0)
        {
            Fields.Children.Remove(MaterialRebind);
            Fields.Children.Remove(MaterialRebindTarget);
            UiLanguage.Bind(Status, TextBlock.TextProperty, referenced ? "MaterialRebindInUse" : "MaterialRebindUnavailable");
        }
        else
        {
            Status.IsVisible = false;
            MaterialRebindTarget.Tag = setting.Name;
            MaterialRebindTarget.ItemsSource = candidates.Select(p => p.Title == p.Name ? p.Name : $"{p.Title} · {p.Name}").ToArray();
            MaterialRebindTarget.SelectedIndex = 0;
            UiLanguage.Bind(MaterialRebindTarget, AutomationProperties.NameProperty,
                () => $"{UiLanguage.Get("MaterialRebind")} · {setting.Name}");
            MaterialRebind.Tag = setting.Name;
            MaterialRebind.Command = new RelayCommand(() =>
            {
                if (MaterialRebindTarget.SelectedIndex >= 0)
                {
                    change(candidates[MaterialRebindTarget.SelectedIndex].Name);
                }
            });
        }
        MaterialRemoveSaved.Command = new RelayCommand(() =>
        {
            if (!referenced)
            {
                change(null);
            }
        });
        MaterialRemoveSaved.Tag = setting.Name;
        MaterialRemoveSaved.IsEnabled = !referenced;
    }
}
