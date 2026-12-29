using Avalonia.Input;

namespace NanoVideo.Desktop.Workbench;

internal record WorkbenchAction(string Group, string Id, KeyGesture? Default)
{
    public string Label => UiLanguage.Get(Id);
}
