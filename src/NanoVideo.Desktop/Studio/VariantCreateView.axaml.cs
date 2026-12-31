using Avalonia.Controls;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class VariantCreateView : UserControl
{
    internal VariantCreateView(NameDialogViewModel model, TimelineDocument source)
    {
        InitializeComponent();
        DataContext = model;
        UiLanguage.Bind(Intro, TextBlock.TextProperty, "VariantCreateHint", source.Name);
        VariantPortrait.IsVisible = source.Width > source.Height;
        UiLanguage.Bind(VariantPortrait, ContentControl.ContentProperty,
            () => $"{UiLanguage.Get("VariantPortrait")}   {source.Height} × {source.Width}");
    }
}
