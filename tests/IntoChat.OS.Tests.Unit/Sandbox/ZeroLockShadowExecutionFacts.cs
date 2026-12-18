using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Kernel.Sandbox;

namespace IntoChat.OS.Tests.Unit.Sandbox;

public sealed class ZeroLockShadowExecutionFacts
{
    [Fact]
    public void StagedKernelStore_StageRevision_SharesSingleRevisionDirectoryAndLeavesSourceUnlocked()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "ic-zerolock-kernel-" + Guid.NewGuid().ToString("N"));
        var sourceDir = Path.Combine(tempRoot, "artifacts", "bin", "IntoChat.OS.Kernel", "debug");
        Directory.CreateDirectory(sourceDir);
        var sourceDll = Path.Combine(sourceDir, StagedKernelStore.KernelAssemblyName);
        File.WriteAllText(sourceDll, "kernel-v1");

        try
        {
            var staged = StagedKernelStore.StageRevision(tempRoot, "abc1234", sourceDir, ["os-a", "os-b"]);

            Assert.Equal(2, staged.Count);
            // Both os-a and os-b share the exact same immutable rev-<sha> entry binary.
            Assert.Equal(staged["os-a"], staged["os-b"], StringComparer.OrdinalIgnoreCase);
            Assert.Contains(Path.Combine("staged-kernel", "rev-abc1234"), staged["os-a"], StringComparison.OrdinalIgnoreCase);

            // Simulate a live Windows process holding a read/no-write lock on the staged binary:
            // overwriting the original artifacts/bin/ file MUST still succeed (zero MSB3027).
            using (var liveLock = new FileStream(staged["os-a"], FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                File.WriteAllText(sourceDll, "kernel-v2-rebuilt");
                Assert.Equal("kernel-v2-rebuilt", File.ReadAllText(sourceDll));
                Assert.True(liveLock.Length > 0);
            }
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void StagedKernelStore_StageBuildOutputShadow_StagesImmutableFingerprintCopy()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "ic-zerolock-shadow-" + Guid.NewGuid().ToString("N"));
        var sourceDir = Path.Combine(tempRoot, "artifacts", "bin", "IntoChat.OS.Kernel", "debug");
        Directory.CreateDirectory(sourceDir);
        var sourceDll = Path.Combine(sourceDir, StagedKernelStore.KernelAssemblyName);
        File.WriteAllText(sourceDll, "kernel-shadow-v1");

        try
        {
            var shadowPath = StagedKernelStore.StageBuildOutputShadow(tempRoot, sourceDir);

            Assert.NotEqual(Path.GetFullPath(sourceDll), Path.GetFullPath(shadowPath), StringComparer.OrdinalIgnoreCase);
            Assert.True(File.Exists(shadowPath));
            Assert.Equal("kernel-shadow-v1", File.ReadAllText(shadowPath));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void LocalConfinedSandboxHost_StageShadowAssembly_LeavesSourceUnlocked()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "ic-zerolock-sandbox-" + Guid.NewGuid().ToString("N"));
        var sourceDir = Path.Combine(tempRoot, "bin");
        var shadowRoot = Path.Combine(tempRoot, "shadow");
        Directory.CreateDirectory(sourceDir);
        var sourceExe = Path.Combine(sourceDir, "IntoChat.OS.Sandbox.dll");
        File.WriteAllText(sourceExe, "sandbox-v1");

        try
        {
            var shadowPath = LocalConfinedSandboxHost.StageShadowAssembly(sourceExe, shadowRoot);

            Assert.NotEqual(Path.GetFullPath(sourceExe), Path.GetFullPath(shadowPath), StringComparer.OrdinalIgnoreCase);
            Assert.True(File.Exists(shadowPath));

            // Simulate a live sandbox worker locking the shadow binary while dotnet build overwrites source.
            using (var liveLock = new FileStream(shadowPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                File.WriteAllText(sourceExe, "sandbox-v2-rebuilt");
                Assert.Equal("sandbox-v2-rebuilt", File.ReadAllText(sourceExe));
                Assert.True(liveLock.Length > 0);
            }
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
