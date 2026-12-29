using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using IntoChat.Invocation;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Telemetry;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Orleans;

namespace IntoChat.Software.Assistant.Internal.Provisioning;

internal static class ProvisionerEndpoints
{
    internal static void Map(IEndpointRouteBuilder endpoints)
    {
        var group = BrainRouteGroups.Brain(endpoints, "/ai/provisioner").AddEndpointFilter(ModuleRouteGuard.Guard);
        group.MapGet("/transfers", HandleListTransfersAsync);
        group.MapGet("/events", HandleEventsAsync);
        group.MapPost("/install", HandleInstallAsync);
        group.MapPost("/pause", HandlePauseAsync);
        group.MapPost("/resume", HandleResumeAsync);
        group.MapPost("/cancel", HandleCancelAsync);
        group.MapPost("/bridge-opt-in", HandleBridgeOptInAsync);
        group.MapPost("/thinking-toggled", HandleThinkingToggled);
    }

    private static IResult HandleEventsAsync(HttpContext http, INeuronProxies brain, IGrainFactory grains, CancellationToken ct)
    {
        var lastEventId = http.Request.Headers["Last-Event-ID"].ToString();
        return TypedResults.ServerSentEvents(StreamTransferTicksAsync(brain, grains, lastEventId, ct), eventType: "transfer");
    }

    private static async IAsyncEnumerable<SseItem<TransferProgressTick>> StreamTransferTicksAsync(
        INeuronProxies brain,
        IGrainFactory grains,
        string? lastEventId,
        [EnumeratorCancellation] CancellationToken ct)
    {
        _ = lastEventId;
        var brainId = OrleansCallerAmbient.CurrentBrainId();
        var provisioner = GetProvisioner(brain);
        long seq = 0;

        var initial = await provisioner.ListTransfersAsync(ct);
        foreach (var snap in initial)
        {
            yield return new SseItem<TransferProgressTick>(
                new TransferProgressTick(brainId, snap.ModelId, snap.Phase, snap.BytesReceived, snap.TotalBytes, snap.SpeedBytesPerSec, snap.EtaSeconds, snap.Error, snap.UpdatedUtc),
                eventType: "transfer")
            {
                EventId = (++seq).ToString(),
            };
        }

        var channel = Channel.CreateBounded<TransferProgressTick>(new BoundedChannelOptions(64)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });

        var observer = new ChannelTransferProgressObserver(channel.Writer);
        var observerRef = grains.CreateObjectReference<ITransferProgressObserver>(observer);
        await provisioner.SubscribeProgressAsync(observerRef);
        try
        {
            await foreach (var tick in channel.Reader.ReadAllAsync(ct))
            {
                yield return new SseItem<TransferProgressTick>(tick, eventType: "transfer")
                {
                    EventId = (++seq).ToString(),
                };
            }
        }
        finally
        {
            try { await provisioner.UnsubscribeProgressAsync(observerRef); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { _ = ex; }
            grains.DeleteObjectReference<ITransferProgressObserver>(observerRef);
        }
    }

    private sealed class ChannelTransferProgressObserver(ChannelWriter<TransferProgressTick> writer) : ITransferProgressObserver
    {
        public void OnProgress(TransferProgressTick tick) => _ = writer.TryWrite(tick);
    }

    private static async Task<IResult> HandleListTransfersAsync(INeuronProxies brain, CancellationToken ct)
    {
        var provisioner = GetProvisioner(brain);
        var items = await provisioner.ListTransfersAsync(ct);
        return Results.Json(items, AiContractsJson.Default.TransferSnapshotArray);
    }

    private static async Task<IResult> HandleInstallAsync(HttpContext http, INeuronProxies brain, CancellationToken ct)
    {
        var (request, bad) = await ReadRequestAsync(http, ct);
        if (bad is not null) { return bad; }

        var provisioner = GetProvisioner(brain);
        var job = await provisioner.EnsureInstalledAsync(new ModelId(request!.Model.Trim()), request.PromoteWhenReady, ct);
        return Results.Json(job, AiContractsJson.Default.DownloadJob, statusCode: StatusCodes.Status202Accepted);
    }

    private static async Task<IResult> HandlePauseAsync(HttpContext http, INeuronProxies brain, CancellationToken ct)
    {
        var (request, bad) = await ReadRequestAsync(http, ct);
        if (bad is not null) { return bad; }

        await GetProvisioner(brain).PauseAsync(new ModelId(request!.Model.Trim()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> HandleResumeAsync(HttpContext http, INeuronProxies brain, CancellationToken ct)
    {
        var (request, bad) = await ReadRequestAsync(http, ct);
        if (bad is not null) { return bad; }

        await GetProvisioner(brain).ResumeAsync(new ModelId(request!.Model.Trim()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> HandleCancelAsync(HttpContext http, INeuronProxies brain, CancellationToken ct)
    {
        var (request, bad) = await ReadRequestAsync(http, ct);
        if (bad is not null) { return bad; }

        await GetProvisioner(brain).UninstallAsync(new ModelId(request!.Model.Trim()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> HandleBridgeOptInAsync(
        INeuronProxies brain,
        IConfiguration configuration,
        CancellationToken ct)
    {
        var bridgeEndpoint = configuration["IntoChatOS:Cloud:GuestBridgeEndpoint"];
        if (string.IsNullOrWhiteSpace(bridgeEndpoint))
        {
            return Results.Problem(
                title: "Guest bridge not configured",
                detail: "IntoChatOS:Cloud:GuestBridgeEndpoint is not configured on this host.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        IntoChatTelemetry.UiOnboardingBridgeOptedIn.Add(1);
        var brainId = new BrainId(OrleansCallerAmbient.CurrentBrainId());
        var registry = brain.Get<IModelRegistry>(new NeuronId(brainId, IModelRegistry.TypeName, IModelRegistry.DefaultKey));
        _ = await registry.SetProfileAsync(RoutingProfile.Balanced, ct);
        return Results.NoContent();
    }

    private static IResult HandleThinkingToggled()
    {
        IntoChatTelemetry.UiThinkingDrawerToggled.Add(1);
        return Results.NoContent();
    }

    private static IModelProvisioner GetProvisioner(INeuronProxies brain)
    {
        var brainId = new BrainId(OrleansCallerAmbient.CurrentBrainId());
        return brain.Get<IModelProvisioner>(new NeuronId(brainId, IModelProvisioner.TypeName, IModelProvisioner.DefaultKey));
    }

    private static async Task<(ProvisionerInstallRequest? Request, IResult? Error)> ReadRequestAsync(HttpContext http, CancellationToken ct)
    {
        ProvisionerInstallRequest? request;
        try
        {
            request = await JsonSerializer.DeserializeAsync(
                http.Request.Body,
                AiContractsJson.Default.ProvisionerInstallRequest,
                ct);
        }
        catch (JsonException)
        {
            return (null, Results.BadRequest("Invalid JSON payload."));
        }

        if (request is null || string.IsNullOrWhiteSpace(request.Model))
        {
            return (null, Results.BadRequest("Field 'model' is required."));
        }

        return (request, null);
    }
}
