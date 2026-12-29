using IntoChat.Capabilities.Connections;
using IntoChat.Capabilities.Identity;
using IntoChat.Host.Http;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Orleans;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace IntoChat.Identity.Connections;

internal sealed record ConnectInput(string? ConnectorId, string? AuthMethodId, string? Value);
internal sealed record LoginInput(string? ConnectorId, string? AuthMethodId, string? Target);
internal sealed record DeviceStartInput(string? ConnectorId, string? AuthMethodId, string? Target);
internal sealed record DevicePollInput(string? FlowId);
internal sealed record LoginUrlResponse(string Url);

internal static class ConnectionEndpoints
{
    internal static void MapConnectionNeurons(this IEndpointRouteBuilder endpoints)
    {
        var group = BrainRouteGroups.Brain(endpoints, "/connections").WithMetadata(GuestSurface.Door.Instance);
        group.MapGet("", ListConnectionsAsync);
        group.MapGet("/requests", async (AuthorityNeurons neurons) => Results.Ok(await neurons.ConnectionRequests(IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId()).ListPending()));
        group.MapPost("/{connectionId}/connect", ConnectAsync);
        group.MapPost("/{connectionId}/login", LoginAsync);
        group.MapPost("/{connectionId}/device/start", DeviceStartAsync);
        group.MapPost("/{connectionId}/device/poll", DevicePollAsync);
        group.MapPost("/{connectionId}/probe", (string connectionId, HttpContext context, AuthorityNeurons neurons) =>
            ProbeAsync(connectionId, context.Request.Query["connectorId"].FirstOrDefault(), context.Request.Query["connectionKey"].FirstOrDefault(), neurons));
        group.MapPost("/{connectorId}/{connectionId}/probe", (string connectorId, string connectionId, AuthorityNeurons neurons) =>
            ProbeAsync(connectionId, connectorId, connectionKey: null, neurons));
        group.MapPost("/{connectionId}/disconnect", (string connectionId, HttpContext context, AuthorityNeurons neurons) =>
            DisconnectAsync(connectionId, context.Request.Query["connectorId"].FirstOrDefault(), context.Request.Query["connectionKey"].FirstOrDefault(), neurons));
        group.MapPost("/{connectorId}/{connectionId}/disconnect", (string connectorId, string connectionId, AuthorityNeurons neurons) =>
            DisconnectAsync(connectionId, connectorId, connectionKey: null, neurons));
    }

    private static async Task<IResult> ListConnectionsAsync(AuthorityNeurons neurons, [FromServices] IReadOnlyList<ConnectorDefinition> connectors)
    {
        var scope = IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId();
        var rows = new List<ConnectionView>();
        var catalog = await neurons.Connections(scope).Read();
        foreach (var key in catalog.Rows.Select(r => r.Key))
        {
            if (!connectors.Any(connector => connector.Id == ConnectionKeys.Parse(key).ConnectorId)) { continue; }
            rows.Add(await neurons.Connection(key).Read());
        }

        return Results.Ok(rows);
    }

    private static async Task<IResult> ConnectAsync(
        string connectionId, ConnectInput input, HttpContext context, AuthorityNeurons neurons,
        [FromServices] IReadOnlyList<ConnectorDefinition> connectors, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input.ConnectorId) || string.IsNullOrWhiteSpace(input.AuthMethodId) || string.IsNullOrWhiteSpace(input.Value)) { return Results.BadRequest(); }
        if (!connectors.Any(connector => connector.Id == input.ConnectorId)) { return BadRequestError($"No composed module declares connector '{input.ConnectorId}'."); }
        if (await ConnectionLogin.UnavailableError(context.RequestServices, input.ConnectorId, input.AuthMethodId, ct) is { } unavailable) { return Conflict(unavailable); }

        var key = ConnectionKeyMatcher.ResolveTargetKey(IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId(), input.ConnectorId, connectionId);
        try { return Results.Ok(await neurons.CallerConnection<IConnection>(context.RequestServices, key).Connect(input.AuthMethodId, input.Value)); }
        catch (ArgumentException error) { return BadRequestError(error.Message); }
    }

    private static async Task<IResult> LoginAsync(string connectionId, LoginInput input, HttpContext context, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input.ConnectorId) || string.IsNullOrWhiteSpace(input.AuthMethodId)) { return Results.BadRequest(); }

        var start = await ConnectionLogin.StartAsync(context.RequestServices, IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId(), connectionId, input.ConnectorId, input.AuthMethodId, input.Target, context.Request, ct);
        return start.Url is { } url
            ? Results.Json(new LoginUrlResponse(url.AbsoluteUri), IdentityJsonContext.Default.LoginUrlResponse)
            : start.Conflict ? Conflict(start.Error ?? "Connector is unavailable.") : BadRequestError(start.Error ?? "Invalid login request.");
    }

    private static async Task<IResult> DeviceStartAsync(
        string connectionId, DeviceStartInput input, HttpContext context, AuthorityNeurons neurons,
        [FromServices] IReadOnlyList<ConnectorDefinition> connectors, [FromServices] IOAuthDeviceFlow deviceFlow, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input.ConnectorId) || string.IsNullOrWhiteSpace(input.AuthMethodId)) { return Results.BadRequest(); }
        if (!connectors.Any(connector => connector.Id == input.ConnectorId)) { return BadRequestError($"No composed module declares connector '{input.ConnectorId}'."); }
        if (await ConnectionLogin.UnavailableError(context.RequestServices, input.ConnectorId, input.AuthMethodId, ct) is { } unavailable) { return Conflict(unavailable); }

        var brainId = IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId();
        var key = ConnectionKeyMatcher.ResolveTargetKey(brainId, input.ConnectorId, connectionId);
        try
        {
            _ = neurons.CallerConnection<IConnection>(context.RequestServices, key);
            var result = await deviceFlow.StartAsync(new BrainId(brainId), key, input.AuthMethodId, input.Target, ct);
            return Results.Json(result, IdentityJsonContext.Default.OAuthDeviceStartResult);
        }
        catch (ArgumentException error) { return BadRequestError(error.Message); }
        catch (InvalidOperationException error) { return Conflict(error.Message); }
    }

    private static async Task<IResult> DevicePollAsync(
        string connectionId, DevicePollInput input, [FromServices] IOAuthDeviceFlow deviceFlow, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(connectionId) || string.IsNullOrWhiteSpace(input.FlowId)) { return Results.BadRequest(); }

        try
        {
            var result = await deviceFlow.PollOnceAsync(new BrainId(IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId()), input.FlowId, connectionId, ct);
            return Results.Json(result, IdentityJsonContext.Default.OAuthDevicePollResult);
        }
        catch (UnauthorizedAccessException) { return Results.StatusCode(StatusCodes.Status403Forbidden); }
        catch (KeyNotFoundException) { return Results.NotFound(); }
        catch (ArgumentException error) { return BadRequestError(error.Message); }
        catch (InvalidOperationException error) { return Conflict(error.Message); }
    }

    private static async Task<IResult> ProbeAsync(
        string connectionId, string? connectorId, string? connectionKey, AuthorityNeurons neurons)
    {
        var keys = await ConnectionKeyMatcher.TrackedAsync(neurons, connectionId, connectorId, connectionKey);
        return keys.Length switch
        {
            0 => Results.NotFound(),
            1 => Results.Ok(await neurons.Connection(keys[0]).Probe()),
            _ => Ambiguous(connectionId),
        };
    }

    private static async Task<IResult> DisconnectAsync(
        string connectionId, string? connectorId, string? connectionKey, AuthorityNeurons neurons)
    {
        var keys = await ConnectionKeyMatcher.TrackedAsync(neurons, connectionId, connectorId, connectionKey);
        if (keys.Length != 1) { return keys.Length == 0 ? Results.NotFound() : Ambiguous(connectionId); }
        await neurons.Connection(keys[0]).Disconnect();
        return Results.Ok();
    }

    private static IResult BadRequestError(string error)
        => Results.Json(new IdentityErrorPayload(error), IdentityJsonContext.Default.IdentityErrorPayload, statusCode: StatusCodes.Status400BadRequest);

    private static IResult Conflict(string error)
        => Results.Json(new IdentityErrorPayload(error), IdentityJsonContext.Default.IdentityErrorPayload, statusCode: StatusCodes.Status409Conflict);

    private static IResult Ambiguous(string connectionId)
        => Conflict($"Connection '{connectionId}' names more than one connector in this brain; specify connectorId or a 3-part connectionKey.");
}
