using System.Text.Json;
using IntoChat.Invocation;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Sandbox.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace IntoChat.Software.Assistant.Internal.Provisioning;

internal static class ProvisionerEndpoints
{
    internal static void Map(IEndpointRouteBuilder endpoints)
    {
        var group = BrainRouteGroups.Brain(endpoints, "/ai/provisioner").AddEndpointFilter(ModuleRouteGuard.Guard);
        group.MapPost("/install", HandleInstallAsync);
    }

    private static async Task<IResult> HandleInstallAsync(HttpContext http, INeuronProxies brain, CancellationToken ct)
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
            return Results.BadRequest("Invalid JSON payload.");
        }

        if (request is null || string.IsNullOrWhiteSpace(request.Model))
        {
            return Results.BadRequest("Field 'model' is required.");
        }

        var brainId = new BrainId(OrleansCallerAmbient.CurrentBrainId());
        var provisioner = brain.Get<IModelProvisioner>(new NeuronId(brainId, IModelProvisioner.TypeName, IModelProvisioner.DefaultKey));
        var job = await provisioner.EnsureInstalledAsync(new ModelId(request.Model.Trim()), request.PromoteWhenReady, ct);
        return Results.Json(job, AiContractsJson.Default.DownloadJob, statusCode: StatusCodes.Status202Accepted);
    }
}
