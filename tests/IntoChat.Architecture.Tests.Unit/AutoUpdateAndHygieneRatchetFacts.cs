using Xunit;

namespace IntoChat.Architecture.Tests.Unit;

public sealed class AutoUpdateAndHygieneRatchetFacts
{
    private static string RepoRoot => FindRepoRoot();

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "IntoChat.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate IntoChat.slnx from AppContext.BaseDirectory.");
    }

    [Fact]
    public void IntoChatOs_InvokesVelopackAppBuildRunAtStartup()
    {
        var path = Path.Combine(RepoRoot, "os", "IntoChat.OS", "Program.cs");
        var source = File.ReadAllText(path);
        Assert.Contains("VelopackApp.Build()", source, StringComparison.Ordinal);
        Assert.Contains(".Run();", source, StringComparison.Ordinal);
        Assert.Contains("OnBeforeUninstallFastCallback", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ReleasePackaging_DeletesCollidingInnoAndStandaloneAppImageScripts()
    {
        Assert.False(File.Exists(Path.Combine(RepoRoot, "eng", "release", "inno", "IntoChatSetup.iss")));
        Assert.False(File.Exists(Path.Combine(RepoRoot, "eng", "release", "linux", "build-appimage.sh")));
    }

    [Fact]
    public void DirectoryPackagesProps_ContainsZeroUnusedOrleansAlphaPackages()
    {
        var source = File.ReadAllText(Path.Combine(RepoRoot, "Directory.Packages.props"));
        Assert.DoesNotContain("Microsoft.Orleans.Journaling", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Microsoft.Orleans.DurableJobs", source, StringComparison.Ordinal);
    }

    [Fact]
    public void AotJsonConverters_UsesNet11GenericGetTypeInfoWithoutCasts()
    {
        var source = File.ReadAllText(Path.Combine(RepoRoot, "sdk", "IntoChat", "Contracts", "AotJsonConverters.cs"));
        Assert.DoesNotContain("GetTypeInfo(typeof(", source, StringComparison.Ordinal);
        Assert.Contains("options.GetTypeInfo<T>()", source, StringComparison.Ordinal);
    }

    [Fact]
    public void OsBundleStage_PublishesWithIntoChatOSProductionOnly()
    {
        var source = File.ReadAllText(Path.Combine(RepoRoot, "tools", "IntoChat.Release", "Distribution", "OsBundleStage.cs"));
        Assert.Contains("-p:IntoChatOSProductionOnly=true", source, StringComparison.Ordinal);
    }
}
