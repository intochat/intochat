using Xunit;
using Zaneris.Software.Passenger.Internal;

namespace Zaneris.Software.Passenger.Specs;

public sealed class PassengerLaunchFacts
{
    private static readonly string Here = Path.GetFullPath(AppContext.BaseDirectory);

    [Fact]
    public void Launch_RunsPassengerHeadlessOverTheWorkspace()
    {
        var launch = PassengerLaunch.Over("/tools/Passenger", Here);

        Assert.Equal("/tools/Passenger", launch.Command);
        Assert.Equal(["--mcp", Here], launch.Arguments!);
        Assert.Equal(Here, launch.WorkingDirectory);
    }

    [Fact]
    public void Launch_IsADifferentConnectionForAnotherWorkspaceOrProgram()
    {
        var launch = PassengerLaunch.Over("/tools/v1/Passenger", Here);

        Assert.Equal(launch.Url, PassengerLaunch.Over("/tools/v1/Passenger", Here).Url);
        Assert.NotEqual(launch.Url, PassengerLaunch.Over("/tools/v1/Passenger", Path.GetTempPath()).Url);
        Assert.NotEqual(launch.Url, PassengerLaunch.Over("/tools/v2/Passenger", Here).Url);
        Assert.True(Uri.TryCreate(launch.Url, UriKind.Absolute, out _));
    }

    [Fact]
    public void Workspace_IsTheFirstFolderNamed()
        => Assert.Equal(Here, PassengerLaunch.Workspace(null, " ", Here, Path.GetTempPath()));

    [Fact]
    public void Workspace_NamedButMissing_IsAnErrorNotAnotherFolder()
    {
        var missing = Path.Combine(Here, "no-such-folder");

        var error = Assert.Throws<DirectoryNotFoundException>(() => PassengerLaunch.Workspace(missing, Here));

        Assert.Contains(missing, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Workspace_NotNamed_SaysWhichSettingToFill()
    {
        var error = Assert.Throws<InvalidOperationException>(() => PassengerLaunch.Workspace(null, ""));

        Assert.Contains("DefaultWorkspaceRoot", error.Message, StringComparison.Ordinal);
    }
}
