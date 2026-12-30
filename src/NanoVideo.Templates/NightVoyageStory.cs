namespace NanoVideo.Application.Library;

// Authored titles and filenames belong to the template and stay stable across UI languages.
internal sealed record NightVoyageStory
{
    public required string Title { get; init; }
    public required string Subtitle { get; init; }
    public required string Portrait { get; init; }
    public required string SecondTitle { get; init; }
    public required string SecondSubtitle { get; init; }
    public required string Collection { get; init; }
    public required string Intro { get; init; }
    public required string Heading { get; init; }
    public required string Subheading { get; init; }
    public required string Series { get; init; }
    public required string Line { get; init; }
    public required string Background { get; init; }
    public required string Sail { get; init; }
    public required string Sea { get; init; }
    public required string VerticalSea { get; init; }
    public required string City { get; init; }
    public required string Stars { get; init; }
    public required string Cover { get; init; }
    public required string Graph { get; init; }
    public required string Glow { get; init; }
    public required string ShootingStars { get; init; }
    public required string Meteor { get; init; }
    public required string Tide { get; init; }
    public required string Rain { get; init; }
    public required string TideFile { get; init; }
    public required string RainFile { get; init; }
    public required string TideRange { get; init; }
    public required string RainRange { get; init; }
    public required string[] Chapters { get; init; }
    public required string[] SecondChapters { get; init; }
}
