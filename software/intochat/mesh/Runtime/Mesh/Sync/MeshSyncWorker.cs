using System.Threading.Channels;
using IntoChat.Access;
using IntoChat.Sdk.Cloud.Mesh;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Sdk.Settings;
using IntoChat.Software.Mesh.Contracts;
using IntoChat.Software.Mesh.Runtime.Mesh.Mls;
using IntoChat.Telemetry;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Orleans;

namespace IntoChat.Software.Mesh.Runtime.Mesh.Sync;

internal sealed record MeshSyncWorkItem(string BrainId, string SyncKey, string? DeviceIdentity);

internal sealed class MeshSyncQueue
{
    private readonly Channel<MeshSyncWorkItem> _channel = Channel.CreateBounded<MeshSyncWorkItem>(
        new BoundedChannelOptions(64) { FullMode = BoundedChannelFullMode.DropOldest });

    public ChannelReader<MeshSyncWorkItem> Reader => _channel.Reader;

    public bool TryEnqueue(MeshSyncWorkItem item) => _channel.Writer.TryWrite(item);
}

/// <summary>
/// Out-of-band host data-plane worker draining <see cref="MeshSyncQueue"/>, sealing outbound
/// brain deltas via <see cref="IMlsGroupService"/> into <see cref="ZeroKnowledgeMailboxClient"/>,
/// pulling offline ciphertexts on reconnect, and delivering deduplicated
/// <see cref="INotificationsInbox"/> notifications.
/// </summary>
internal sealed class MeshSyncWorker(
    MeshSyncQueue queue,
    IMlsGroupService mls,
    ZeroKnowledgeMailboxClient mailbox,
    IGrainFactory grains,
    TimeProvider clock,
    ILogger<MeshSyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var item in queue.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await ProcessWorkItemAsync(item, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "MeshSyncWorker iteration skipped for brain '{BrainId}'.", item.BrainId);
            }
        }
    }

    internal async Task ProcessWorkItemAsync(MeshSyncWorkItem item, CancellationToken ct)
    {
        var brainId = new BrainId(item.BrainId);
        using var callerScope = OrleansCallerAmbient.Instance.Enter(Caller.OfKernel(brainId));
        var syncGrain = grains.GetGrain<IMeshSync>(new NeuronId(brainId, IMeshSync.TypeName, item.SyncKey).ToString());
        var status = await syncGrain.GetStatusAsync(ct);

        var groupId = string.IsNullOrWhiteSpace(status.PersonalMlsGroupId)
            ? $"personal-mesh:{item.BrainId}"
            : status.PersonalMlsGroupId;
        var identity = string.IsNullOrWhiteSpace(item.DeviceIdentity)
            ? $"{item.BrainId}@local-device"
            : item.DeviceIdentity;

        var epoch = mls.EnsureGroup(identity, groupId);
        var lastPushed = status.LastPushedSequence;
        var lastApplied = status.LastAppliedSequence;
        var appliedCount = 0;

        // 1. Seal & push outbound deltas to zero-knowledge mailbox
        var outbox = await syncGrain.DrainOutboxAsync(64, ct);
        foreach (var delta in outbox)
        {
            var ciphertext = mls.EncryptMessage(identity, groupId, delta.PlaintextDelta);
            var stored = mailbox.AppendCiphertext(groupId, delta.StreamKey, identity, ciphertext);
            lastPushed = Math.Max(lastPushed, stored.Sequence);
            appliedCount++;
        }

        // 2. Pull any unread ciphertexts from other devices in the personal MLS group
        var inbound = mailbox.PullAfter(groupId, lastApplied, 64);
        var replicated = new List<DeltaEnvelope>();
        foreach (var entry in inbound)
        {
            lastApplied = Math.Max(lastApplied, entry.Sequence);
            if (string.Equals(entry.SenderIdentity, identity, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                var plaintext = mls.DecryptMessage(identity, groupId, entry.MlsCiphertext);
                replicated.Add(new DeltaEnvelope(entry.Sequence, epoch, entry.StreamKey, plaintext, clock.GetUtcNow()));
            }
            catch (InvalidOperationException)
            {
                // Epoch mismatch or foreign sender; skip safely.
            }
        }

        if (replicated.Count > 0)
        {
            var mesh = grains.GetGrain<IMesh>($"{item.BrainId}/{IMesh.DefaultKey}");
            var report = await mesh.ReplicateDeltas(replicated.ToArray());
            appliedCount += report.AppliedCount;
        }

        if (appliedCount > 0)
        {
            IntoChatTelemetry.MeshSyncDeltasApplied.Add(appliedCount);
            await syncGrain.ReportCheckpointAsync(lastPushed, lastApplied, epoch, appliedCount, ct);

            try
            {
                var inbox = grains.GetGrain<INotificationsInbox>(INotificationsInbox.Key(item.BrainId).ToString());
                _ = await inbox.SendAsync(
                    new NotificationRequest(
                        Title: "Personal Mesh Synced",
                        Body: $"Encrypted {appliedCount} OpenMLS delta(s) in '{groupId}' (Epoch #{epoch}).",
                        Priority: NotificationPriority.Low,
                        Category: "mesh.sync",
                        ActionUrl: "app://mesh",
                        DedupeKey: $"mesh-sync:{groupId}:{Math.Max(lastPushed, lastApplied)}"),
                    ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Skipping MeshSync notification delivery.");
            }
        }
    }
}
