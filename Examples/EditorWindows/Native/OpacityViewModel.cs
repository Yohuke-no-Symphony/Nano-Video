using System.Windows.Input;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Extensions;

namespace Guides;

public sealed class OpacityViewModel
{
    public OpacityViewModel(DesktopInspectorContext context)
    {
        const string FIELD = nameof(ClipTransform.Opacity);
        Field = context.PropertyField(FIELD);
        Half = new RelayCommand(() => context.Commit(FIELD, new(new PropertyValue(.5))));
    }

    public Control Field { get; }
    public ICommand Half { get; }
}
