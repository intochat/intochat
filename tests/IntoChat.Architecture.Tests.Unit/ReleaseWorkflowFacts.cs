using System.Text.RegularExpressions;

namespace IntoChat.Architecture.Tests.Unit;

public sealed partial class ReleaseWorkflowFacts
{
    private static readonly string Workflows = Path.Combine(ArchitectureSourceScanner.FindRepoRoot(), ".github", "workflows");

    [GeneratedRegex(@"\{\s*platform:\s*(?<platform>[\w-]+),\s*os:\s*(?<os>[\w.-]+)", RegexOptions.CultureInvariant)]
    private static partial Regex MatrixEntryRegex();

    [GeneratedRegex(@"matrix\.os == '(?<os>[^']+)'", RegexOptions.CultureInvariant)]
    private static partial Regex ExactImageRegex();

    [GeneratedRegex(@"^\s*for p in (?<platforms>[\w -]+); do\s*$", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex DryRunLoopRegex();

    [Fact]
    public void PackageDesktop_SendsOnlyTheLinuxX64BuildToTheSelfHostedX64Runner()
    {
        var job = Job("_release-clients.yaml", "package-desktop");
        var runsOn = Line(job, "runs-on:");
        Assert.Contains("\"X64\"", runsOn, StringComparison.Ordinal);

        var selfHostedImage = Assert.Single(ExactImageRegex().Matches(runsOn)).Groups["os"].Value;
        var selfHosted = MatrixEntryRegex().Matches(job)
            .Where(entry => string.Equals(entry.Groups["os"].Value, selfHostedImage, StringComparison.OrdinalIgnoreCase))
            .Select(static entry => entry.Groups["platform"].Value);

        Assert.Equal(["linux-x64"], selfHosted);
    }

    [Fact]
    public void PackagingDryRun_CoversEveryPlatformTheReleaseBuilds()
    {
        var released = MatrixEntryRegex().Matches(Read("_release-clients.yaml"))
            .Select(static entry => entry.Groups["platform"].Value)
            .Order(StringComparer.Ordinal);
        var loop = Assert.Single(DryRunLoopRegex().Matches(Job("_ci-dotnet.yaml", "package-dry-run")));
        var dryRun = loop.Groups["platforms"].Value
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Order(StringComparer.Ordinal);

        Assert.Equal(["android", "ios", "linux-arm64", "linux-x64", "osx-arm64", "win-x64"], released);
        Assert.Equal(released, dryRun);
    }

    [Fact]
    public void LinuxArm64Packaging_GetsFlutterFromSourceAndTheAppImageTool()
    {
        // Flutter publishes no Linux arm64 archive, and Velopack writes an AppImage with mksquashfs.
        var toolchain = File.ReadAllText(Path.Combine(Workflows, "..", "actions", "setup-toolchain", "action.yaml"));
        Assert.Contains("channel: ${{ runner.os == 'Linux' && runner.arch == 'ARM64' && 'master' || 'stable' }}", toolchain, StringComparison.Ordinal);

        var aptInstall = Assert.Single(Job("_release-clients.yaml", "package-desktop").Split('\n'), static line => line.Contains("apt-get install", StringComparison.Ordinal));
        Assert.Contains("squashfs-tools", aptInstall.Split(' '));
    }

    [Theory]
    [InlineData("release.yaml", "containers", "needs.gate.outputs.tag != ''")]
    [InlineData("release.yaml", "deploy-cloud", "needs.gate.outputs.tag != ''")]
    [InlineData("_release-packages.yaml", "publish-packages", "inputs.tag != ''")]
    [InlineData("_release-clients.yaml", "publish-desktop", "inputs.tag != ''")]
    [InlineData("_release-clients.yaml", "publish-mobile", "inputs.tag != ''")]
    public void PublishingJobs_RunOnlyForATag(string workflow, string job, string condition)
    {
        var jobCondition = Line(Job(workflow, job), "if:");

        Assert.Contains(condition, jobCondition, StringComparison.Ordinal);
        Assert.DoesNotContain("||", jobCondition, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("'tools/IntoChat.Release/**'")]
    [InlineData("'tools/IntoChat.Aspire/**'")]
    [InlineData("'.github/actions/setup-toolchain/**'")]
    [InlineData("'.github/workflows/{ci,_ci-dotnet,release}.yaml'")]
    public void PackagingFilter_StartsTheDryRunForTheFilesThatDefineIt(string pattern)
    {
        var filter = Regex.Match(Read("ci.yaml"), @"^ {12}packaging:\n(?<patterns>(?: {14}- .*\n)+)", RegexOptions.Multiline | RegexOptions.CultureInvariant);

        Assert.Contains(pattern, filter.Groups["patterns"].Value.Split('\n').Select(static line => line.Trim(' ', '-')));
    }

    private static string Read(string workflow)
        => File.ReadAllText(Path.Combine(Workflows, workflow)).ReplaceLineEndings("\n");

    private static string Job(string workflow, string job)
    {
        var match = Regex.Match(Read(workflow), $@"^  {Regex.Escape(job)}:\n(?:(?:    .*)?\n)+", RegexOptions.Multiline | RegexOptions.CultureInvariant);
        Assert.True(match.Success, $"{workflow} has no job '{job}'.");
        return match.Value;
    }

    private static string Line(string job, string key)
        => Assert.Single(job.Split('\n'), line => line.StartsWith($"    {key}", StringComparison.Ordinal));
}
