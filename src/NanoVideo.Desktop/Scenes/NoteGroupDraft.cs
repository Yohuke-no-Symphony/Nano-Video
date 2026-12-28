using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Scenes;

internal sealed partial class NoteGroupDraft : ObservableObject
{
    private readonly NoteGroupDefinition original;

    public NoteGroupDraft(NoteGroupDefinition group)
    {
        original = group;
        name = group.Name;
        keywords = string.Join(Environment.NewLine, group.MatchNames);
        colorText = group.Color == 0 ? "" : $"#{group.Color:X8}";
        columns = group.MinimumColumns == 0 ? "" : group.MinimumColumns.ToString();
    }

    public Guid Id => original.Id;

    [ObservableProperty]
    private string name;

    [ObservableProperty]
    private string keywords;

    [ObservableProperty]
    private string colorText;

    [ObservableProperty]
    private string columns;

    public NoteGroupDefinition Read(bool validate)
    {
        var words = Keywords.Split(['\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var color = default(Color);
        var minimum = 0;
        if (validate)
        {
            if (string.IsNullOrWhiteSpace(Name))
            {
                throw new InvalidDataException(UiLanguage.Get("GroupNameRequired"));
            }
            if (!string.IsNullOrWhiteSpace(ColorText) &&
                (!ColorText.StartsWith('#') || ColorText.Length is not (7 or 9) || !Color.TryParse(ColorText, out color)))
            {
                throw new InvalidDataException(UiLanguage.Get("ColorInvalidArgb"));
            }
            if (!string.IsNullOrWhiteSpace(Columns) && (!int.TryParse(Columns, out minimum) || minimum < 0))
            {
                throw new InvalidDataException(UiLanguage.Get("GroupColumnsInvalid"));
            }
        }
        return original with
        {
            Name = Name.Trim(), MatchNames = words, Color = color.ToUInt32(), MinimumColumns = minimum
        };
    }
}
