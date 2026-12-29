using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using IntoChat.Invocation;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Work;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Orleans;

namespace IntoChat.Software.Assistant.Internal.Activity;

internal sealed record ActivityRunningItemDto(
    string Kind,
    string Id,
    string Title,
    string Phase,
    double? Progress = null,
    string? Detail = null,
    bool CanPause = false,
    bool CanResume = false,
    bool CanCancel = true);

internal sealed record ActivityNotificationDto(
    string Id,
    string Title,
    string Body,
    string Category,
    bool Read,
    DateTimeOffset CreatedAt,
    string? ActionUrl = null);

internal sealed record ActivitySnapshotDto(
    ActivityRunningItemDto[] Running,
    ActivityNotificationDto[] Notifications,
    int UnreadCount,
    string? AssistantName = null);

internal sealed record ActivityEventDto(
    string Kind,
    ActivityRunningItemDto? Item = null,
    ActivitySnapshotDto? Snapshot = null);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(ActivityRunningItemDto))]
[JsonSerializable(typeof(ActivityRunningItemDto[]))]
[JsonSerializable(typeof(ActivityNotificationDto))]
[JsonSerializable(typeof(ActivityNotificationDto[]))]
[JsonSerializable(typeof(ActivitySnapshotDto))]
[JsonSerializable(typeof(ActivityEventDto))]
internal sealed partial class ActivityJsonContext : JsonSerializerContext;

internal static partial class BrainActivityEndpoints
{
    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional grain read '{Source}' failed while building activity snapshot.")]
    private static partial void LogActivityReadFailed(ILogger logger, string source, Exception ex);

    internal static void Map(IEndpointRouteBuilder endpoints)
    {
        var group = BrainRouteGroups.Brain(endpoints, "/activity").AddEndpointFilter(ModuleRouteGuard.Guard);
        group.MapGet("/snapshot", HandleSnapshotAsync);
        group.MapGet("/events", HandleEventsAsync);
        group.MapPost("/{kind}/{id}/{action}", HandleActionAsync);
    }

    private static async Task<IResult> HandleSnapshotAsync(INeuronProxies brain, ILoggerFactory loggerFactory, CancellationToken ct)
    {
        var snap = await BuildSnapshotAsync(brain, loggerFactory.CreateLogger(typeof(BrainActivityEndpoints)), ct);
        return Results.Json(snap, ActivityJsonContext.Default.ActivitySnapshotDto);
    }

    private static IResult HandleEventsAsync(HttpContext http, INeuronProxies brain, IGrainFactory grains, ActivityEventBroker broker, ILoggerFactory loggerFactory, CancellationToken ct)
    {
        var lastEventId = http.Request.Headers["Last-Event-ID"].ToString();
        return TypedResults.ServerSentEvents(
            StreamActivityAsync(brain, grains, broker, loggerFactory.CreateLogger(typeof(BrainActivityEndpoints)), lastEventId, ct));
    }

    private static async Task<IResult> HandleActionAsync(
        string kind,
        string id,
        string action,
        INeuronProxies brain,
        IAgentTurnDispatcher? turnDispatcher,
        CancellationToken ct)
    {
        var brainId = new BrainId(OrleansCallerAmbient.CurrentBrainId());
        var normKind = kind.Trim().ToLowerInvariant();
        var normAction = action.Trim().ToLowerInvariant();

        switch (normKind)
        {
            case "transfer":
                {
                    var prov = brain.Get<IModelProvisioner>(new NeuronId(brainId, IModelProvisioner.TypeName, IModelProvisioner.DefaultKey));
                    var modelId = new ModelId(id);
                    if (normAction == "pause") { await prov.PauseAsync(modelId, ct); }
                    else if (normAction == "resume") { await prov.ResumeAsync(modelId, ct); }
                    else if (normAction is "cancel" or "uninstall") { await prov.UninstallAsync(modelId, ct); }
                    else { return Results.BadRequest($"Unknown transfer action '{action}'."); }
                    return Results.NoContent();
                }

            case "orchestration":
                {
                    var orch = brain.Get<IOrchestrator>(new NeuronId(brainId, "ai.orchestrator", "index"));
                    _ = await orch.Steer(id, new OrchestrationSteerRequest(normAction), ct);
                    return Results.NoContent();
                }

            case "turn":
                {
                    if (turnDispatcher is not null)
                    {
                        await turnDispatcher.CancelAsync(brainId, new AgentTurnCancelled(id, string.Empty), ct);
                    }

                    return Results.NoContent();
                }

            default:
                return Results.BadRequest($"Unknown activity kind '{kind}'.");
        }
    }

    private static async Task<ActivitySnapshotDto> BuildSnapshotAsync(INeuronProxies brain, ILogger logger, CancellationToken ct)
    {
        var brainId = new BrainId(OrleansCallerAmbient.CurrentBrainId());

        async Task<TransferSnapshot[]> ReadTransfersAsync()
        {
            try { return await brain.Get<IModelProvisioner>(new NeuronId(brainId, IModelProvisioner.TypeName, IModelProvisioner.DefaultKey)).ListTransfersAsync(ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { LogActivityReadFailed(logger, "provisioner", ex); return []; }
        }

        async Task<OrchestrationRunDto[]> ReadOrchestrationsAsync()
        {
            try { return await brain.Get<IOrchestrator>(new NeuronId(brainId, "ai.orchestrator", "index")).Active(ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { LogActivityReadFailed(logger, "orchestrator", ex); return []; }
        }

        async Task<(ActivityNotificationDto[] Items, int Unread)> ReadNotificationsAsync()
        {
            try
            {
                var inbox = brain.Get<INotificationsInbox>(INotificationsInbox.Key(brainId.Value));
                var listTask = inbox.ListAsync(50, false, ct);
                var unreadTask = inbox.UnreadCountAsync(ct);
                await Task.WhenAll(listTask, unreadTask);
                var mapped = listTask.Result.Select(static n => new ActivityNotificationDto(n.Id, n.Title, n.Body, n.Category ?? "general", n.Read, n.CreatedUtc, n.ActionUrl)).ToArray();
                return (mapped, unreadTask.Result);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { LogActivityReadFailed(logger, "notifications", ex); return ([], 0); }
        }

        async Task<string> ReadAssistantNameAsync()
        {
            try
            {
                var primary = await brain.Get<IAgentDirectory>(new NeuronId(brainId, IAgentDirectory.TypeName, IAgentDirectory.DefaultKey)).GetPrimaryAsync(ct);
                return !string.IsNullOrWhiteSpace(primary.DisplayName) ? primary.DisplayName.Trim() : "Ino";
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { LogActivityReadFailed(logger, "agent-directory", ex); return "Ino"; }
        }

        var transfersTask = ReadTransfersAsync();
        var orchTask = ReadOrchestrationsAsync();
        var notesTask = ReadNotificationsAsync();
        var nameTask = ReadAssistantNameAsync();
        await Task.WhenAll(transfersTask, orchTask, notesTask, nameTask);

        var running = new List<ActivityRunningItemDto>();
        foreach (var t in transfersTask.Result)
        {
            if (t.Phase is TransferPhase.Queued or TransferPhase.Downloading or TransferPhase.Verifying or TransferPhase.Paused)
            {
                double? pct = t.TotalBytes > 0 ? Math.Clamp(t.BytesReceived / (double)t.TotalBytes, 0.0, 1.0) : null;
                running.Add(new ActivityRunningItemDto(
                    Kind: "transfer",
                    Id: t.ModelId.Value,
                    Title: $"Downloading {t.ModelId.Value}",
                    Phase: t.Phase.ToString(),
                    Progress: pct,
                    Detail: t.SpeedBytesPerSec > 0 ? $"{t.SpeedBytesPerSec / (1024d * 1024d):0.1} MB/s" : t.Error,
                    CanPause: t.Phase == TransferPhase.Downloading,
                    CanResume: t.Phase == TransferPhase.Paused,
                    CanCancel: true));
            }
        }

        foreach (var r in orchTask.Result)
        {
            double? pct = r.Steps.Length > 0
                ? r.Steps.Count(static s => string.Equals(s.Phase, OrchestrationPhases.Completed, StringComparison.OrdinalIgnoreCase)) / (double)r.Steps.Length
                : null;
            running.Add(new ActivityRunningItemDto(
                Kind: "orchestration",
                Id: r.RunId,
                Title: r.Goal,
                Phase: r.Phase,
                Progress: pct,
                Detail: r.Summary ?? $"Steps: {r.Steps.Length}",
                CanPause: string.Equals(r.Phase, OrchestrationPhases.Running, StringComparison.OrdinalIgnoreCase),
                CanResume: string.Equals(r.Phase, OrchestrationPhases.Paused, StringComparison.OrdinalIgnoreCase),
                CanCancel: true));
        }

        var (notes, unread) = notesTask.Result;
        return new ActivitySnapshotDto([.. running], notes, unread, nameTask.Result);
    }

    private static async IAsyncEnumerable<SseItem<string>> StreamActivityAsync(
        INeuronProxies brain,
        IGrainFactory grains,
        ActivityEventBroker broker,
        ILogger logger,
        string? lastEventId,
        [EnumeratorCancellation] CancellationToken ct)
    {
        _ = lastEventId;
        var brainId = new BrainId(OrleansCallerAmbient.CurrentBrainId());
        long seq = 0;

        var snap = await BuildSnapshotAsync(brain, logger, ct);
        yield return new SseItem<string>(
            JsonSerializer.Serialize(new ActivityEventDto("snapshot", Snapshot: snap), ActivityJsonContext.Default.ActivityEventDto),
            eventType: "activity")
        {
            EventId = (++seq).ToString(),
        };

        var merged = Channel.CreateBounded<ActivityEventDto>(new BoundedChannelOptions(64)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });

        var prov = brain.Get<IModelProvisioner>(new NeuronId(brainId, IModelProvisioner.TypeName, IModelProvisioner.DefaultKey));
        var observer = new ChannelObserver(merged.Writer);
        var observerRef = grains.CreateObjectReference<ITransferProgressObserver>(observer);
        await prov.SubscribeProgressAsync(observerRef);
        var (subId, brokerReader) = broker.Subscribe(brainId.Value);
        using var pumpCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pumpTask = Task.Run(async () =>
        {
            try
            {
                await foreach (var ev in brokerReader.ReadAllAsync(pumpCts.Token))
                {
                    _ = merged.Writer.TryWrite(ev);
                }
            }
            catch (OperationCanceledException) { }
        }, CancellationToken.None);

        try
        {
            await foreach (var ev in merged.Reader.ReadAllAsync(ct))
            {
                yield return new SseItem<string>(
                    JsonSerializer.Serialize(ev, ActivityJsonContext.Default.ActivityEventDto),
                    eventType: "activity")
                {
                    EventId = (++seq).ToString(),
                };
            }
        }
        finally
        {
            await pumpCts.CancelAsync();
            broker.Unsubscribe(brainId.Value, subId);
            merged.Writer.TryComplete();
            try { await pumpTask; }
            catch (OperationCanceledException) { }
            try { await prov.UnsubscribeProgressAsync(observerRef); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { LogActivityReadFailed(logger, "unsubscribe", ex); }
            grains.DeleteObjectReference<ITransferProgressObserver>(observerRef);
        }
    }

    private sealed class ChannelObserver(ChannelWriter<ActivityEventDto> writer) : ITransferProgressObserver
    {
        public void OnProgress(TransferProgressTick t)
        {
            double? pct = t.TotalBytes > 0 ? Math.Clamp(t.BytesReceived / (double)t.TotalBytes, 0.0, 1.0) : null;
            var item = new ActivityRunningItemDto(
                Kind: "transfer",
                Id: t.ModelId.Value,
                Title: $"Downloading {t.ModelId.Value}",
                Phase: t.Phase.ToString(),
                Progress: pct,
                Detail: t.SpeedBytesPerSec > 0 ? $"{t.SpeedBytesPerSec / (1024d * 1024d):0.1} MB/s" : t.Error,
                CanPause: t.Phase == TransferPhase.Downloading,
                CanResume: t.Phase == TransferPhase.Paused,
                CanCancel: true);
            _ = writer.TryWrite(new ActivityEventDto("transfer", Item: item));
        }
    }
}
