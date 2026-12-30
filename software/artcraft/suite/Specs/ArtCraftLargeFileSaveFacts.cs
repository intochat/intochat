using ArtCraft.Software.Suite.Contracts;
using ArtCraft.Software.Suite.Internal;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Cas;
using IntoChat.Sdk.Tools;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace ArtCraft.Software.Suite.Specs;

public sealed class ArtCraftLargeFileSaveFacts
{
    [Fact]
    public async Task RecordLeasedSaveAsync_Handles_Large_12MiB_File_Without_Orleans_Rpc_Blob()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"artcraft-large-save-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var filePath = Path.Combine(tempDir, "IntoChat.figcraft");
            var initialBytes = new byte[1024];
            initialBytes[0] = 0x50;
            await File.WriteAllBytesAsync(filePath, initialBytes, TestContext.Current.CancellationToken);

            // 12 MiB payload (> Orleans default 10 MiB MaxMessageBodySize, larger than IntoChat.figcraft)
            var largeBytes = new byte[12 * 1024 * 1024];
            largeBytes[0] = 0x46;
            largeBytes[^1] = 0x43;

            var cas = new InMemoryFastCdcInformationStore();
            await using var harness = await SoftwareTestHarness<ArtCraftSuiteSoftware>.StartAsync(
                SoftwareRuntimeMode.OrleansTestCluster,
                defaultBrain: "owner",
                configureFakes: services =>
                {
                    services.Replace(ServiceDescriptor.Singleton<IFastCdcInformationStore>(cas));
                    services.Replace(ServiceDescriptor.Singleton<IStorageMounts>(new TestEmptyStorageMounts()));
                    services.Replace(ServiceDescriptor.Singleton<ISoftwareMcpToolProvider>(new TestNoOpMcpToolProvider()));
                },
                ct: TestContext.Current.CancellationToken);

            // Simulate HTTP edge atomic write + FastCDC snapshot, then lightweight Orleans metadata commit
            var rollback = await cas.PutAsync(initialBytes, "application/octet-stream", TestContext.Current.CancellationToken);
            var tmpPath = $"{filePath}.tmp.{Guid.NewGuid():N}";
            await File.WriteAllBytesAsync(tmpPath, largeBytes, TestContext.Current.CancellationToken);
            File.Move(tmpPath, filePath, overwrite: true);
            var stored = await cas.PutAsync(largeBytes, "application/octet-stream", TestContext.Current.CancellationToken);

            var studio = harness.Get<IArtCraftStudio>("owner/figcraft");
            var result = await studio.RecordLeasedSaveAsync(
                filePath,
                largeBytes.LongLength,
                stored.Manifest.RootCid.Value,
                rollback.Manifest.RootCid.Value,
                saveId: "save-large-12mb",
                saveAs: false,
                ct: TestContext.Current.CancellationToken);

            Assert.True(result.Succeeded);
            Assert.Equal("save-large-12mb", result.SaveId);
            Assert.Equal(12L * 1024 * 1024, result.BytesWritten);
            Assert.Equal(rollback.Manifest.RootCid.Value, result.RollbackCid);
            Assert.Equal(1, result.Revision);
            Assert.Equal(12L * 1024 * 1024, new FileInfo(filePath).Length);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void BuildFsShimScript_Intercepts_Detached_File_Inputs_And_ShowOpenFilePicker()
    {
        var script = ArtCraftWebEndpoints.BuildFsShimScript();
        Assert.Contains("HTMLInputElement.prototype.click", script, StringComparison.Ordinal);
        Assert.Contains("window.showOpenFilePicker", script, StringComparison.Ordinal);
        Assert.Contains("intochat:fs-open", script, StringComparison.Ordinal);
        Assert.Contains("intochat:fs-open-result", script, StringComparison.Ordinal);
        Assert.Contains("new DataTransfer()", script, StringComparison.Ordinal);
    }

    private sealed class TestEmptyStorageMounts : IStorageMounts
    {
        public Task<IReadOnlyList<StorageMount>> ListAsync(BrainId brain, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<StorageMount>>([]);
    }

    private sealed class TestNoOpMcpToolProvider : ISoftwareMcpToolProvider
    {
        public IReadOnlyList<SoftwareDescriptor> ListMcpSoftware() => [];

        public Task<IReadOnlyList<SoftwareMcpToolInfo>> ListToolsAsync(
            SoftwareId softwareId,
            IReadOnlyDictionary<string, string>? authHeaders = null,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<SoftwareMcpToolInfo>>([]);

        public Task<SoftwareMcpCallResult> InvokeToolAsync(
            SoftwareId softwareId,
            string toolName,
            string argumentsJson = "{}",
            IReadOnlyDictionary<string, string>? authHeaders = null,
            CancellationToken ct = default)
            => Task.FromResult(new SoftwareMcpCallResult(false, string.Empty, "noop"));
    }
}
