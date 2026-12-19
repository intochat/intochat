using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Errors;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Runtime.Http;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Devices;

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
internal sealed partial class DevicesHttpJson : JsonSerializerContext;

internal static partial class DevicesEndpoints
{
    internal static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = BrainRouteGroups.Brain(endpoints, "/devices").WithMetadata(BrainRouteGroups.GuestClosed.Instance);
        group.MapGet("/this", GetThisAsync);
        group.MapGet("/compute/nodes", GetComputeNodesAsync);
        MapLinkEndpoints(group);
        group.MapGet("/{machineId}", GetDeviceAsync);
        group.MapPost("/{machineId}/install", PostInstallAsync);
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
            : await router.ListNodesAsync(new DigitalBrain.BrainId(BrainScope.CurrentId()), http.RequestAborted).ConfigureAwait(false);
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
            var device = SiloNeurons.Get<IDevice>(http.RequestServices, IDevice.Key(BrainScope.CurrentId(), machineId));
            var view = await device.Read().ConfigureAwait(false);
            http.Response.ContentType = "application/json; charset=utf-8";
            await JsonSerializer.SerializeAsync(http.Response.Body, view, DevicesHttpJson.Default.DeviceView, http.RequestAborted).ConfigureAwait(false);
        }
        catch (ServiceUnavailableException error) { await WriteErrorAsync(http, StatusCodes.Status503ServiceUnavailable, error.Message).ConfigureAwait(false); }
    }

    private static async Task PostInstallAsync(HttpContext http)
    {
        if (!InPerson(http, ownerOnly: true)) { http.Response.StatusCode = StatusCodes.Status403Forbidden; return; }

        var machineId = http.Request.RouteValues["machineId"]?.ToString();
        if (string.IsNullOrWhiteSpace(machineId)) { await WriteErrorAsync(http, StatusCodes.Status400BadRequest, "Machine id is required.").ConfigureAwait(false); return; }

        var request = await TryReadInstallRequestAsync(http).ConfigureAwait(false);
        if (request is null || string.IsNullOrWhiteSpace(request.Model)) { return; }

        try
        {
            var device = SiloNeurons.Get<IDevice>(http.RequestServices, IDevice.Key(BrainScope.CurrentId(), machineId));
            await device.Install(new ModelId(request.Model.Trim())).ConfigureAwait(false);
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
