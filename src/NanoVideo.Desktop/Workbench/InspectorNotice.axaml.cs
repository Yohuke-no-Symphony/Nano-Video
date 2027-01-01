using Avalonia.Controls;
using Avalonia.Markup.Xaml.MarkupExtensions;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class InspectorNotice : UserControl
{
    internal InspectorNotice(UiLabel message, bool error = true, UiLabel? heading = null)
    {
        InitializeComponent();
        Name = error ? "InspectorError" : "InspectorWarning";
        if (!error)
        {
            Symbol.Kind = "Alert";
            Stripe.Bind(Border.BackgroundProperty, new DynamicResourceExtension("WorkbenchWarning"));
        }
        (heading ?? UiLanguage.Resource(error ? "Console.Errors" : "Console.Warnings")).Bind(Heading, TextBlock.TextProperty);
        message.Bind(Message, TextBlock.TextProperty);
    }
}
