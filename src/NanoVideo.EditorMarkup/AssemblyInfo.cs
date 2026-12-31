global using Avalonia;
global using Avalonia.Input;
global using Avalonia.Media;
using Avalonia.Metadata;

// Expose the project dialect without also importing Avalonia.Controls.Button, which lacks Icon.
[assembly: XmlnsDefinition("https://github.com/avaloniaui", "NanoVideo.EditorMarkup")]
[assembly: XmlnsDefinition("https://github.com/avaloniaui", "NanoVideo")]
