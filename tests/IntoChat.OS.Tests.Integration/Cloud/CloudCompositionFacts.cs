using Azure.Data.Tables;
using Azure.Storage.Blobs;
using Azure.Storage.Queues;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Orleans;
using Orleans.Runtime;
using Orleans.Storage;

namespace DigitalBrain.Runtime.Orleans.Azure.Tests.Integration;

public sealed class AzuriteFixtureFacts
{
    [Theory]
    [InlineData("UseDevelopmentStorage=true", true, false, AzuriteMode.UseConfigured)]
    [InlineData("UseDevelopmentStorage=true", false, true, AzuriteMode.UseConfigured)]
    [InlineData(null, false, true, AzuriteMode.StartContainer)]
    [InlineData(null, true, true, AzuriteMode.StartContainer)]
    [InlineData(null, false, false, AzuriteMode.Skip)]
    [InlineData("", true, false, AzuriteMode.Fail)]
    [InlineData(null, true, false, AzuriteMode.Fail)]
    public void In_CI_a_missing_Azurite_fails_and_never_skips(string? configured, bool ci, bool docker, AzuriteMode expected)
        => Assert.Equal(expected, AzuriteFixture.Decide(configured, ci, docker));

    [Theory]
    [InlineData(0)]
    [InlineData(17)]
    public async Task Process_output_keeps_pull_progress_out_of_successful_container_ids(int exitCode)
    {
        using var home = new TempHome();
        Directory.CreateDirectory(home.Path);
        var windows = OperatingSystem.IsWindows();
        var script = Path.Combine(home.Path, windows ? "output.cmd" : "output.sh");
        await File.WriteAllTextAsync(script, windows
            ? $"@echo off\r\necho container-id\r\necho image-pull-status 1>&2\r\nexit /b {exitCode}\r\n"
            : $"printf 'container-id\\n'\nprintf 'image-pull-status\\n' >&2\nexit {exitCode}\n", TestContext.Current.CancellationToken);

        var (code, output) = await AzuriteFixture.Run(windows ? "cmd.exe" : "/bin/sh",
            windows ? $"/d /c \"{script}\"" : $"\"{script}\"", TimeSpan.FromSeconds(10));

        Assert.Equal(exitCode, code);
        if (exitCode == 0) { Assert.Equal("container-id", output.Trim()); }
        else
        {
            Assert.Contains("container-id", output, StringComparison.Ordinal);
            Assert.Contains("image-pull-status", output, StringComparison.Ordinal);
        }
    }
}

public sealed class CloudCompositionFacts(AzuriteFixture azurite)
{
    [Fact]
    public async Task A_cloud_silo_with_the_host_cluster_store_round_trips_platform_state_through_blob_storage_across_restarts()
    {
        var ct = TestContext.Current.CancellationToken;
        var storage = azurite.Require();
        var clusterId = "c" + Guid.NewGuid().ToString("N")[..12];
        using var home = new TempHome();
        var fake = new FakeClusterStore();

        await SeedCloudProbeAsync(storage, home.Path, fake, clusterId, ct);
        var blobs = new BlobServiceClient(storage).GetBlobContainerClient(RuntimeOptions.Default.GrainStateContainer);
        Assert.True((await blobs.ExistsAsync(ct)).Value);
        await VerifyCloudProbeAfterRestartAsync(storage, home.Path, fake, clusterId, ct);
        Assert.Equal(2, fake.Registered);
    }

    private static async Task SeedCloudProbeAsync(string storage, string homePath, FakeClusterStore fake, string clusterId, CancellationToken ct)
    {
        using var host = CloudHosts.Build(storage, homePath, fake, clusterId, typeof(DriveModule));
        var services = host.Services;
        Assert.Same(fake, services.GetRequiredKeyedService<IGrainStorage>(RuntimeOptions.Default.ClusterGrainStorage));
        Assert.IsType<AzureBlobGrainStorage>(services.GetRequiredKeyedService<IGrainStorage>(RuntimeOptions.Default.PlatformGrainStorage));
        Assert.Equal(CloudHosts.MasterKey, services.GetRequiredService<IConfiguration>()[RuntimeOptions.Default.MasterKeyKey]);
        await host.StartAsync(ct);
        await services.GetRequiredService<IGrainFactory>().GetGrain<ICloudProbeGrain>("p1").Set(42);
        Assert.Single(await services.GetRequiredService<IGrainFactory>().GetGrain<IManagementGrain>(0).GetHosts(true, ct));
        await host.StopAsync(ct);
    }

    private static async Task VerifyCloudProbeAfterRestartAsync(string storage, string homePath, FakeClusterStore fake, string clusterId, CancellationToken ct)
    {
        using var host = CloudHosts.Build(storage, homePath, fake, clusterId, typeof(DriveModule));
        await host.StartAsync(ct);
        Assert.Equal(42, await host.Services.GetRequiredService<IGrainFactory>().GetGrain<ICloudProbeGrain>("p1").Get());
        await host.StopAsync(ct);
    }

    [Fact]
    public async Task BrainStorage_over_Azurite_AzureBlobGrainStorage_commits_large_batches_in_parallel_with_O1_outbox_size()
    {
        var ct = TestContext.Current.CancellationToken;
        var storage = azurite.Require();
        var clusterId = "b" + Guid.NewGuid().ToString("N")[..12];
        var brainId = "azplaud" + Guid.NewGuid().ToString("N")[..8];
        using var home = new TempHome();
        var payload50Kb = new string('Ж', 25_000);

        await WriteParallelBrainBatchWavesAsync(storage, home.Path, clusterId, brainId, payload50Kb, ct);
        await AssertAzuriteOutboxAndEntryBlobsAsync(storage, brainId, ct);
        await AssertReloadedBrainBatchAsync(storage, home.Path, clusterId, brainId, payload50Kb.Length, ct);
    }

    private static async Task WriteParallelBrainBatchWavesAsync(string storage, string homePath, string clusterId, string brainId, string payload50Kb, CancellationToken ct)
    {
        using var host = CloudHosts.Build(storage, homePath, new BrainStorageRegistration(), clusterId, typeof(DriveModule));
        await host.StartAsync(ct);
        var clusterStore = host.Services.GetRequiredKeyedService<IGrainStorage>(RuntimeOptions.Default.ClusterGrainStorage);
        Assert.IsType<AzureBlobGrainStorage>(host.Services.GetRequiredKeyedService<IGrainStorage>(RuntimeOptions.Default.PlatformGrainStorage));
        await clusterStore.WriteStateAsync("memory-entry", GrainId.Create("neuron.host", $"{brainId}/ai.memory-entry/init"), new GrainState<CloudTranscriptProbe>(new CloudTranscriptProbe { Text = "init" }));

        for (var wave = 0; wave < 2; wave++)
        {
            await RunParallelBatchWaveAsync(clusterStore, host.Services.GetRequiredService<IBrainJournalWriter>(), brainId, payload50Kb, wave, ct);
        }

        await host.StopAsync(ct);
    }

    private static Task RunParallelBatchWaveAsync(IGrainStorage clusterStore, IBrainJournalWriter journalWriter, string brainId, string payload50Kb, int wave, CancellationToken ct)
    {
        var tasks = Enumerable.Range(wave * 32, 32).Select(async idx =>
        {
            var gs = new GrainState<CloudTranscriptProbe>(new CloudTranscriptProbe { Text = $"{idx}:{payload50Kb}" });
            await clusterStore.WriteStateAsync("memory-entry", GrainId.Create("neuron.host", $"{brainId}/ai.memory-entry/plaud:rec-{idx}"), gs);
            gs.State = new CloudTranscriptProbe { Text = $"{idx}-v2:{payload50Kb}" };
            await clusterStore.WriteStateAsync("memory-entry", GrainId.Create("neuron.host", $"{brainId}/ai.memory-entry/plaud:rec-{idx}"), gs);
        });
        var signalTasks = Enumerable.Range(0, 8).Select(async pubIdx =>
        {
            for (var s = 0; s < 4; s++)
            {
                var statePayload = System.Text.Encoding.UTF8.GetBytes($"{{\"turn\":{s}}}");
                var expected = wave == 0 && s == 0 ? (long?)null : wave * 4 + s;
                await journalWriter.Append(brainId, new JournalStateWrite($"neuron.host/{brainId}/chat.thread/t-{pubIdx}", "thread", JournalStateChange.Write, expected, statePayload, null),
                    $"{brainId}/chat.thread/t-{pubIdx}", [new JournalSignalWrite("chat.message", System.Text.Encoding.UTF8.GetBytes($"{{\"seq\":{s}}}"))], ct);
            }
        });
        return Task.WhenAll([.. tasks, .. signalTasks]);
    }

    private static async Task AssertAzuriteOutboxAndEntryBlobsAsync(string storage, string brainId, CancellationToken ct)
    {
        var container = new BlobServiceClient(storage).GetBlobContainerClient(RuntimeOptions.Default.GrainStateContainer);
        long outboxBlobBytes = -1;
        var entryBlobCount = 0;
        await foreach (var blob in container.GetBlobsAsync(cancellationToken: ct))
        {
            if (!blob.Name.Contains(brainId, StringComparison.Ordinal)) { continue; }
            if (blob.Name.Contains("_outbox", StringComparison.Ordinal) || blob.Name.Contains("brain.journal", StringComparison.Ordinal))
            {
                outboxBlobBytes = blob.Properties.ContentLength ?? 0;
            }
            else if (blob.Name.Contains("ai.memory-entry", StringComparison.Ordinal))
            {
                entryBlobCount++;
            }
        }
        Assert.True(entryBlobCount >= 64, $"Expected >= 64 per-entry blobs in Azurite, found {entryBlobCount}.");
        Assert.InRange(outboxBlobBytes, 1, 32_768);
    }

    private static async Task AssertReloadedBrainBatchAsync(string storage, string homePath, string clusterId, string brainId, int payloadLength, CancellationToken ct)
    {
        using var host = CloudHosts.Build(storage, homePath, new BrainStorageRegistration(), clusterId, typeof(DriveModule));
        await host.StartAsync(ct);
        var readBack = new GrainState<CloudTranscriptProbe>(new CloudTranscriptProbe());
        await host.Services.GetRequiredKeyedService<IGrainStorage>(RuntimeOptions.Default.ClusterGrainStorage)
            .ReadStateAsync("memory-entry", GrainId.Create("neuron.host", $"{brainId}/ai.memory-entry/plaud:rec-63"), readBack);
        Assert.True(readBack.RecordExists);
        Assert.StartsWith("63-v2:", readBack.State!.Text, StringComparison.Ordinal);
        Assert.Equal(6 + payloadLength, readBack.State.Text.Length);
        var signalPage = await host.Services.GetRequiredService<IBrainJournalWriter>().ReadSince(brainId, 0, 200, ct);
        Assert.Equal((64, 64), (signalPage.Last, signalPage.Signals.Count));
        await host.StopAsync(ct);
    }

    private sealed class CloudTranscriptProbe
    {
        public string Text { get; set; } = string.Empty;
    }
}
