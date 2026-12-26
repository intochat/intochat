using IntoChat.Software.Cloud.Contracts;
using System.Text;
using IntoChat.Sdk.Storage;
using IntoChat.Testing;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Cloud.Specs;

[Binding]
public sealed class CloudDriveSteps : IAsyncDisposable
{
    private SoftwareTestHarness<CloudSoftware>? _harness;

    [When(@"""(.*)"" writes ""(.*)"" to CloudDriveStorage")]
    public async Task WhenWritesToCloudDrive(string user, string relativePath)
    {
        _harness = await SoftwareTestHarness<CloudSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: user);

        var folder = Path.GetDirectoryName(relativePath)?.Replace('\\', '/') ?? string.Empty;
        var fileName = Path.GetFileName(relativePath);
        var plan = WritePlan.WriteFile(new ItemId(folder), fileName, Encoding.UTF8.GetBytes("# Spec"), ConflictPolicy.Overwrite);
        var opId = await _harness.Get<ICloudDriveStorage>().Write(plan);
        Assert.False(string.IsNullOrWhiteSpace(opId.Value));
    }

    [Then(@"StorageRef ""(.*)"" is indexed with a ShardCid and storage\.item\.changed is emitted")]
    public async Task ThenIndexedWithShardCid(string relativePath)
    {
        var entry = await _harness!.Get<ICloudDriveStorage>().GetEntryAsync(relativePath);
        Assert.NotNull(entry);
        Assert.StartsWith("cid:sha256:", entry!.ShardCid, StringComparison.Ordinal);
        Assert.Contains(
            _harness.EmittedSignals<StorageItemChanged>(),
            s => string.Equals(s.Uri.Value, $"storage://cloud/{relativePath}", StringComparison.OrdinalIgnoreCase));
    }

    [Then(@"CloudIntegrationBroker lists ""(.*)"", ""(.*)"", ""(.*)"", ""(.*)"", and ""(.*)""")]
    public async Task ThenBrokerListsProviders(string p1, string p2, string p3, string p4, string p5)
    {
        var providers = await _harness!.Get<ICloudIntegrationBroker>().SupportedProvidersAsync();
        Assert.Contains(p1, providers);
        Assert.Contains(p2, providers);
        Assert.Contains(p3, providers);
        Assert.Contains(p4, providers);
        Assert.Contains(p5, providers);
    }

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }
}
