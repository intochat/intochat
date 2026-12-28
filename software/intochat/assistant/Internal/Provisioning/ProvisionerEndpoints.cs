using System.Text.Json;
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

namespace IntoChat.Software.Assistant.Internal.Provisioning;

internal static class ProvisionerEndpoints
{
    internal static void Map(IEndpointRouteBuilder endpoints)
    {
        var group = BrainRouteGroups.Brain(endpoints, "/ai/provisioner").AddEndpointFilter(ModuleRouteGuard.Guard);
        group.MapGet("/transfers", HandleListTransfersAsync);
        group.MapPost("/install", HandleInstallAsync);
        group.MapPost("/pause", HandlePauseAsync);
        group.MapPost("/resume", HandleResumeAsync);
        group.MapPost("/cancel", HandleCancelAsync);
        group.MapPost("/bridge-opt-in", HandleBridgeOptInAsync);
        group.MapPost("/thinking-toggled", HandleThinkingToggled);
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

    private static async Task<IResult> HandleBridgeOptInAsync(INeuronProxies brain, CancellationToken ct)
    {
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
