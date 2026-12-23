using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Errors;
using IntoChat.Host.Devices;
using IntoChat.Host.Http;
using IntoChat.Host.Http.Surface;
using IntoChat.Host.Machine;
using IntoChat.Host.Orleans;
using IntoChat.Modules.AI;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.AI.Onboarding;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules.Devices;

internal sealed record DeviceThisResponse(string MachineId);
internal sealed record DeviceInstallRequest(string? Model);
internal sealed record DeviceEnrollLinkRequest(string? Uri = null, string? Server = null, string? Code = null);
internal sealed record DeviceErrorResponse(string Error);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(DeviceThisResponse))]
[JsonSerializable(typeof(DeviceInstallRequest))]
[JsonSerializable(typeof(DeviceEnrollLinkRequest))]
[JsonSerializable(typeof(DeviceErrorResponse))]
[JsonSerializable(typeof(DeviceView))]
[JsonSerializable(typeof(ConnectedComputeNode))]
[JsonSerializable(typeof(ConnectedComputeNode[]))]
[JsonSerializable(typeof(Link.LinkStatus))]
[JsonSerializable(typeof(PendingDeviceEnrollmentInfo))]
[JsonSerializable(typeof(DetectedSubscriptionDto))]
[JsonSerializable(typeof(DetectedSubscriptionDto[]))]
[JsonSerializable(typeof(HardwareFitSummaryDto))]
[JsonSerializable(typeof(OnboardingProbeResponse))]
internal sealed partial class DevicesHttpJson : JsonSerializerContext;

internal static partial class DevicesEndpoints
{
    internal static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = BrainRouteGroups.Brain(endpoints, "/devices").WithMetadata(BrainRouteGroups.GuestClosed.Instance);
        _ = group.MapGet("/this", GetThisAsync);
        _ = group.MapGet("/onboarding/probe", GetOnboardingProbeAsync);
        _ = group.MapGet("/compute/nodes", GetComputeNodesAsync);
        MapLinkEndpoints(group);
        _ = group.MapGet("/{machineId}", GetDeviceAsync);
        _ = group.MapPost("/{machineId}/install", PostInstallAsync);
        _ = group.MapPost("/{machineId}/pause", PostPauseAsync);
        _ = group.MapPost("/{machineId}/resume", PostResumeAsync);
    }

    private static bool InPerson(HttpContext http, bool ownerOnly)
        => HttpCaller.Current(http) is { } caller
            && http.Request.RouteValues["brainId"] is string brain && string.Equals(caller.Brain.Value, brain, StringComparison.Ordinal)
            && caller.IsPersonInPerson(caller.Brain)
            && (!ownerOnly || caller.IsOwnerPresent);

    private static async Task GetComputeNodesAsync(HttpContext http)
    {
        if (!InPerson(http, ownerOnly: false)) { http.Response.StatusCode = StatusCodes.Status403Forbidden; return; }

        var router = http.RequestServices.GetService<IConnectedComputeRouter>();
        var nodes = router is null
            ? []
            : await router.ListNodesAsync(new DigitalBrain.BrainId(IntoChat.Host.Runtime.OrleansCallerAmbient.CurrentBrainId()), http.RequestAborted).ConfigureAwait(false);
        http.Response.ContentType = "application/json; charset=utf-8";
        await JsonSerializer.SerializeAsync(http.Response.Body, nodes, DevicesHttpJson.Default.ConnectedComputeNodeArray, http.RequestAborted).ConfigureAwait(false);
    }

    private static async Task GetThisAsync(HttpContext http)
    {
        if (!InPerson(http, ownerOnly: false)) { http.Response.StatusCode = StatusCodes.Status403Forbidden; return; }

        var thisMachine = http.RequestServices.GetRequiredService<MachineId>();
        http.Response.ContentType = "application/json; charset=utf-8";
        await JsonSerializer.SerializeAsync(http.Response.Body, new DeviceThisResponse(thisMachine.Value), DevicesHttpJson.Default.DeviceThisResponse, http.RequestAborted).ConfigureAwait(false);
    }

    private static async Task GetDeviceAsync(HttpContext http)
    {
        if (!InPerson(http, ownerOnly: false)) { http.Response.StatusCode = StatusCodes.Status403Forbidden; return; }

        var machineId = http.Request.RouteValues["machineId"]?.ToString();
        if (string.IsNullOrWhiteSpace(machineId)) { await WriteErrorAsync(http, StatusCodes.Status400BadRequest, "Machine id is required.").ConfigureAwait(false); return; }

        try
        {
            var device = http.RequestServices.GetService<IDevice>()
                ?? SiloNeurons.Get<IDevice>(http.RequestServices, IDevice.Key(IntoChat.Host.Runtime.OrleansCallerAmbient.CurrentBrainId(), machineId));
            var view = await device.Read().ConfigureAwait(false);
            http.Response.ContentType = "application/json; charset=utf-8";
            await JsonSerializer.SerializeAsync(http.Response.Body, view, DevicesHttpJson.Default.DeviceView, http.RequestAborted).ConfigureAwait(false);
        }
        catch (ServiceUnavailableException error) { await WriteErrorAsync(http, StatusCodes.Status503ServiceUnavailable, error.Message).ConfigureAwait(false); }
    }

    private static async Task PostInstallAsync(HttpContext http)
        => await PostDeviceQueueActionAsync(http, static (device, model) => device.Install(model)).ConfigureAwait(false);

    private static async Task PostPauseAsync(HttpContext http)
        => await PostDeviceQueueActionAsync(http, static (device, model) => device.Pause(model)).ConfigureAwait(false);

    private static async Task PostResumeAsync(HttpContext http)
        => await PostDeviceQueueActionAsync(http, static (device, model) => device.Resume(model)).ConfigureAwait(false);

    private static async Task GetOnboardingProbeAsync(HttpContext http)
    {
        if (!InPerson(http, ownerOnly: false)) { http.Response.StatusCode = StatusCodes.Status403Forbidden; return; }

        var probe = CreateOnboardingProbe(http.RequestServices);
        var result = await probe.ProbeAsync(http.RequestAborted).ConfigureAwait(false);
        http.Response.ContentType = "application/json; charset=utf-8";
        await JsonSerializer.SerializeAsync(http.Response.Body, result, DevicesHttpJson.Default.OnboardingProbeResponse, http.RequestAborted).ConfigureAwait(false);
    }

    private static SubscriptionOnboardingProbe CreateOnboardingProbe(IServiceProvider services)
    {
        if (services.GetService<SubscriptionOnboardingProbe>() is { } custom) { return custom; }
        var deploymentCreds = services.GetService<IAiCredentials>();
        var keys = services.GetService<BrainKeyAvailability>();
        var scopedCreds = deploymentCreds is not null && keys is not null
            ? new BrainAwareCredentials(deploymentCreds, keys, IntoChat.Host.Runtime.OrleansCallerAmbient.CurrentBrainId())
            : deploymentCreds;
        return new SubscriptionOnboardingProbe(
            services.GetService<IHardwareProbe>(),
            scopedCreds,
            services.GetServices<ILocalRuntime>());
    }

    private static async Task PostDeviceQueueActionAsync(HttpContext http, Func<IDevice, ModelId, Task> action)
    {
        if (!InPerson(http, ownerOnly: true)) { http.Response.StatusCode = StatusCodes.Status403Forbidden; return; }

        var machineId = http.Request.RouteValues["machineId"]?.ToString();
        if (string.IsNullOrWhiteSpace(machineId)) { await WriteErrorAsync(http, StatusCodes.Status400BadRequest, "Machine id is required.").ConfigureAwait(false); return; }

        var request = await TryReadInstallRequestAsync(http).ConfigureAwait(false);
        if (request is null || string.IsNullOrWhiteSpace(request.Model)) { return; }

        try
        {
            var device = http.RequestServices.GetService<IDevice>()
                ?? SiloNeurons.Get<IDevice>(http.RequestServices, IDevice.Key(IntoChat.Host.Runtime.OrleansCallerAmbient.CurrentBrainId(), machineId));
            await action(device, new ModelId(request.Model.Trim())).ConfigureAwait(false);
            http.Response.StatusCode = StatusCodes.Status202Accepted;
        }
        catch (ArgumentException error) { await WriteErrorAsync(http, StatusCodes.Status400BadRequest, error.Message).ConfigureAwait(false); }
        catch (ServiceUnavailableException error) { await WriteErrorAsync(http, StatusCodes.Status503ServiceUnavailable, error.Message).ConfigureAwait(false); }
    }

    private static async Task<DeviceInstallRequest?> TryReadInstallRequestAsync(HttpContext http)
    {
        try
        {
            var request = await JsonSerializer.DeserializeAsync(http.Request.Body, DevicesHttpJson.Default.DeviceInstallRequest, http.RequestAborted).ConfigureAwait(false);
            if (request is null || string.IsNullOrWhiteSpace(request.Model))
            {
                await WriteErrorAsync(http, StatusCodes.Status400BadRequest, "A model id is required.").ConfigureAwait(false);
                return null;
            }

            return request;
        }
        catch (JsonException)
        {
            await WriteErrorAsync(http, StatusCodes.Status400BadRequest, "Request body must be valid JSON.").ConfigureAwait(false);
            return null;
        }
    }

    private static async Task WriteErrorAsync(HttpContext http, int statusCode, string message)
    {
        http.Response.StatusCode = statusCode;
        http.Response.ContentType = "application/json; charset=utf-8";
        await JsonSerializer.SerializeAsync(http.Response.Body, new DeviceErrorResponse(message), DevicesHttpJson.Default.DeviceErrorResponse, http.RequestAborted).ConfigureAwait(false);
    }
}
