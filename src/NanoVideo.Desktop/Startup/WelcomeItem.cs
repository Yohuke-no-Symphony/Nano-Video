namespace NanoVideo.Desktop.Startup;

internal abstract record WelcomeItem
{
    public bool Selectable => this is RecentProjectRow;
}
