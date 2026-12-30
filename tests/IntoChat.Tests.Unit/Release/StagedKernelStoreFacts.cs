using IntoChat.Release.Hosting;
using IntoChat.Tests.Support;

namespace IntoChat.Tests.Unit.Release;

public sealed class StagedKernelStoreFacts
{
    [Fact]
    public void StagedKernelStore_FindDefaultBuildOutputDirectory_ResolvesArtifactsBuildOutput()
    {
        var repoRoot = TestHome.RepoRoot();
        var artifactsRelease = Path.Combine(repoRoot, "artifacts", "bin", "IntoChat.Kernel", "release");
        Assert.True(Directory.Exists(artifactsRelease), $"Expected Release artifacts directory at '{artifactsRelease}'.");

        var resolved = StagedKernelStore.FindDefaultBuildOutputDirectory(repoRoot, "Release");
        Assert.NotNull(resolved);
        Assert.True(File.Exists(Path.Combine(resolved!, StagedKernelStore.KernelAssemblyName)));
    }
}
