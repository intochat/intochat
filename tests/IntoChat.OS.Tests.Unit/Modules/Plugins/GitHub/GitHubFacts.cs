namespace IntoChat.OS.Modules.Microsoft.GitHub.Tests.Unit;

public sealed class GitHubFacts
{
    [Fact]
    public void ThePullRequestChangesAreDistinctBits()
    {
        var all = Enum.GetValues<PullRequestChange>();

        Assert.Equal(all.Length, all.Select(change => (int)change).Distinct().Count());
        Assert.All(all, change => Assert.Equal(1, int.PopCount((int)change)));
    }

    [Fact]
    public void ChangesCombineAndTestAsFlags()
    {
        var watched = PullRequestChange.Opened | PullRequestChange.Checks;

        Assert.True(watched.HasFlag(PullRequestChange.Checks));
        Assert.False(watched.HasFlag(PullRequestChange.Closed));
        Assert.Equal(9, (int)watched);
    }

    [Fact]
    public void ANewConfigurationIsNotConfiguredAndValidates()
    {
        var options = new GitHubModuleOptions();

        options.Validate();

        Assert.Equal(0, options.AppId);
        Assert.Null(options.PublicOrigin);
        Assert.False(options.ManageAppWebhook);
    }

    [Fact]
    public void TheSectionNameIsTheGithubModulesOptionsSection()
    {
        Assert.Contains("github", GitHubModuleOptions.SectionName, StringComparison.OrdinalIgnoreCase);
    }
}
