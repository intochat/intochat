using IntoChat.Release.Hosting;
using IntoChat.Tests.Support;

namespace IntoChat.Tests.Unit.Release;

public sealed class StagedKernelStoreFacts
{
    [Fact]
    public void StagedKernelStore_FindDefaultBuildOutputDirectory_ResolvesArtifactsBuildOutput()
    {
        using var tempRepo = new TestHome();
        var artifactsRelease = Path.Combine(tempRepo.Path, "artifacts", "bin", "IntoChat.Kernel", "release");
        var artifactsDebug = Path.Combine(tempRepo.Path, "artifacts", "bin", "IntoChat.Kernel", "debug");
        Directory.CreateDirectory(artifactsRelease);
        Directory.CreateDirectory(artifactsDebug);
        File.WriteAllBytes(Path.Combine(artifactsRelease, StagedKernelStore.KernelAssemblyName), []);
        File.WriteAllBytes(Path.Combine(artifactsDebug, StagedKernelStore.KernelAssemblyName), []);

        var resolved = StagedKernelStore.FindDefaultBuildOutputDirectory(tempRepo.Path, "Release");
        Assert.Equal(artifactsRelease, resolved);
        Assert.True(File.Exists(Path.Combine(resolved!, StagedKernelStore.KernelAssemblyName)));
    }
}
