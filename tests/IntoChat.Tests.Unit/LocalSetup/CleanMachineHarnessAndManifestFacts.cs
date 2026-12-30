using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Manifests;
using IntoChat.Tests.Support;

namespace IntoChat.Tests.Unit.LocalSetup;

public sealed class CleanMachineHarnessAndManifestFacts
{
    [Fact]
    public void CleanMachineHarness_EnforcesHomeIsolation_AndSileroVadManifestIntegrity()
    {
        using var home = new TestHome();
        Assert.True(Directory.Exists(home.Path), "Expected TestHome to create a clean INTOCHAT_HOME directory.");
        Assert.Empty(Directory.EnumerateFileSystemEntries(home.Path));

        var manifest = OfficialModelCatalog.SileroVadV5;
        Assert.Equal(new ModelId("silero-vad-v5"), manifest.Id);
        Assert.Equal(DistributionZone.Bundled, manifest.Zone);
        var artifact = Assert.Single(manifest.Artifacts);
        Assert.Equal("silero_vad_v5.onnx", artifact.FileName);
        Assert.StartsWith("https://huggingface.co/", artifact.DownloadUri.AbsoluteUri, StringComparison.Ordinal);
        Assert.DoesNotContain("/main/", artifact.DownloadUri.AbsoluteUri, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/master/", artifact.DownloadUri.AbsoluteUri, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(64, artifact.Sha256.Length);
        Assert.True(artifact.Bytes > 2_000_000L, $"Expected Silero VAD v5 to be > 2 MB, got {artifact.Bytes}.");
    }
}
