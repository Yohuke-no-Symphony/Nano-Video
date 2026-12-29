using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Tests;

public sealed class UserDataDirectoryTests
{
    [Fact]
    public void ExplicitAbsoluteProfilesResolveIndependentlyOfTheCurrentWorkingDirectory()
    {
        var home = Path.GetTempPath();
        Assert.Equal(Path.Combine(home, "NanoVideo"), UserDataDirectory.Resolve(null, home));
        Assert.Equal(Path.Combine(home, "Private"), UserDataDirectory.Resolve(Path.Combine(home, "Studio", "..", "Private", ""), home));
        Assert.Throws<ArgumentException>(() => UserDataDirectory.Resolve("relative", home));
        Assert.Throws<ArgumentException>(() => UserDataDirectory.Resolve("../app", home));
    }
}
