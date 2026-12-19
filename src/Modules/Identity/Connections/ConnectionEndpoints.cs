using DigitalBrain;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Runtime.Http;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Identity.Connections;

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
        group.MapGet("/requests", async (AuthorityNeurons neurons) => Results.Ok(await neurons.ConnectionRequests(BrainScope.CurrentId()).ListPending()));
        group.MapPost("/{connectionId}/connect", ConnectAsync);
        group.MapPost("/{connectionId}/login", LoginAsync);
        group.MapPost("/{connectionId}/device/start", DeviceStartAsync);
        group.MapPost("/{connectionId}/device/poll", DevicePollAsync);
        group.MapPost("/{connectionId}/probe", (string connectionId, HttpContext context, AuthorityNeurons neurons, CancellationToken ct) =>
            ProbeAsync(connectionId, context.Request.Query["connectorId"].FirstOrDefault(), context.Request.Query["connectionKey"].FirstOrDefault(), context, neurons, ct));
        group.MapPost("/{connectorId}/{connectionId}/probe", (string connectorId, string connectionId, HttpContext context, AuthorityNeurons neurons, CancellationToken ct) =>
            ProbeAsync(connectionId, connectorId, connectionKey: null, context, neurons, ct));
        group.MapPost("/{connectionId}/disconnect", (string connectionId, HttpContext context, AuthorityNeurons neurons, CancellationToken ct) =>
            DisconnectAsync(connectionId, context.Request.Query["connectorId"].FirstOrDefault(), context.Request.Query["connectionKey"].FirstOrDefault(), context, neurons, ct));
        group.MapPost("/{connectorId}/{connectionId}/disconnect", (string connectorId, string connectionId, HttpContext context, AuthorityNeurons neurons, CancellationToken ct) =>
            DisconnectAsync(connectionId, connectorId, connectionKey: null, context, neurons, ct));
    }

    private static async Task<IResult> ListConnectionsAsync(AuthorityNeurons neurons, [FromServices] IReadOnlyList<ConnectorDefinition> connectors)
    {
        var scope = BrainScope.CurrentId();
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
        if (await RequireConnectorAllowedAsync(context, input.ConnectorId, ct) is { } claimPrompt) { return claimPrompt; }
        if (!connectors.Any(connector => connector.Id == input.ConnectorId)) { return BadRequestError($"No composed module declares connector '{input.ConnectorId}'."); }
        if (await ConnectionLogin.UnavailableError(context.RequestServices, input.ConnectorId, input.AuthMethodId, ct) is { } unavailable) { return Conflict(unavailable); }

        var key = ConnectionKeyMatcher.ResolveTargetKey(BrainScope.CurrentId(), input.ConnectorId, connectionId);
        try { return Results.Ok(await neurons.CallerConnection<IConnection>(context.RequestServices, key).Connect(input.AuthMethodId, input.Value)); }
        catch (ArgumentException error) { return BadRequestError(error.Message); }
    }

    private static async Task<IResult> LoginAsync(string connectionId, LoginInput input, HttpContext context, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input.ConnectorId) || string.IsNullOrWhiteSpace(input.AuthMethodId)) { return Results.BadRequest(); }
        if (await RequireConnectorAllowedAsync(context, input.ConnectorId, ct) is { } claimPrompt) { return claimPrompt; }

        var start = await ConnectionLogin.StartAsync(context.RequestServices, BrainScope.CurrentId(), connectionId, input.ConnectorId, input.AuthMethodId, input.Target, context.Request, ct);
        return start.Url is { } url
            ? Results.Json(new LoginUrlResponse(url.AbsoluteUri), IdentityJsonContext.Default.LoginUrlResponse)
            : start.Conflict ? Conflict(start.Error ?? "Connector is unavailable.") : BadRequestError(start.Error ?? "Invalid login request.");
    }

    private static async Task<IResult> DeviceStartAsync(
        string connectionId, DeviceStartInput input, HttpContext context, AuthorityNeurons neurons,
        [FromServices] IReadOnlyList<ConnectorDefinition> connectors, [FromServices] IOAuthDeviceFlow deviceFlow, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input.ConnectorId) || string.IsNullOrWhiteSpace(input.AuthMethodId)) { return Results.BadRequest(); }
        if (await RequireConnectorAllowedAsync(context, input.ConnectorId, ct) is { } claimPrompt) { return claimPrompt; }
        if (!connectors.Any(connector => connector.Id == input.ConnectorId)) { return BadRequestError($"No composed module declares connector '{input.ConnectorId}'."); }
        if (await ConnectionLogin.UnavailableError(context.RequestServices, input.ConnectorId, input.AuthMethodId, ct) is { } unavailable) { return Conflict(unavailable); }

        var brainId = BrainScope.CurrentId();
        var key = ConnectionKeyMatcher.ResolveTargetKey(brainId, input.ConnectorId, connectionId);
        try
        {
            _ = neurons.CallerConnection<IConnection>(context.RequestServices, key);
            var result = await deviceFlow.StartAsync(new BrainId(brainId), key, input.AuthMethodId, input.Target, ct);
            return Results.Json(result, IdentityJsonContext.Default.OAuthDeviceStartResult);
        }
        catch (ClaimRequiredException error) { return ClaimPromptResult.FromDecision(error.Decision); }
        catch (ArgumentException error) { return BadRequestError(error.Message); }
        catch (InvalidOperationException error) { return Conflict(error.Message); }
    }

    private static async Task<IResult> DevicePollAsync(
        string connectionId, DevicePollInput input, HttpContext context, [FromServices] IOAuthDeviceFlow deviceFlow, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(connectionId) || string.IsNullOrWhiteSpace(input.FlowId)) { return Results.BadRequest(); }
        if (await RequireConnectorAllowedAsync(context, connectorId: null, ct) is { } claimPrompt) { return claimPrompt; }

        try
        {
            var result = await deviceFlow.PollOnceAsync(new BrainId(BrainScope.CurrentId()), input.FlowId, connectionId, ct);
            return Results.Json(result, IdentityJsonContext.Default.OAuthDevicePollResult);
        }
        catch (ClaimRequiredException error) { return ClaimPromptResult.FromDecision(error.Decision); }
        catch (UnauthorizedAccessException) { return Results.StatusCode(StatusCodes.Status403Forbidden); }
        catch (KeyNotFoundException) { return Results.NotFound(); }
        catch (ArgumentException error) { return BadRequestError(error.Message); }
        catch (InvalidOperationException error) { return Conflict(error.Message); }
    }

    private static async Task<IResult> ProbeAsync(
        string connectionId, string? connectorId, string? connectionKey, HttpContext context, AuthorityNeurons neurons, CancellationToken ct)
    {
        if (await RequireConnectorAllowedAsync(context, connectorId, ct) is { } claimPrompt) { return claimPrompt; }
        var keys = await ConnectionKeyMatcher.TrackedAsync(neurons, connectionId, connectorId, connectionKey);
        return keys.Length switch
        {
            0 => Results.NotFound(),
            1 => Results.Ok(await neurons.Connection(keys[0]).Probe()),
            _ => Ambiguous(connectionId),
        };
    }

    private static async Task<IResult> DisconnectAsync(
        string connectionId, string? connectorId, string? connectionKey, HttpContext context, AuthorityNeurons neurons, CancellationToken ct)
    {
        if (await RequireConnectorAllowedAsync(context, connectorId, ct) is { } claimPrompt) { return claimPrompt; }
        var keys = await ConnectionKeyMatcher.TrackedAsync(neurons, connectionId, connectorId, connectionKey);
        if (keys.Length != 1) { return keys.Length == 0 ? Results.NotFound() : Ambiguous(connectionId); }
        await neurons.Connection(keys[0]).Disconnect();
        return Results.Ok();
    }

    private static async Task<IResult?> RequireConnectorAllowedAsync(HttpContext context, string? connectorId, CancellationToken ct)
    {
        if (context.RequestServices.GetService<IBrainCapabilityPolicy>() is { } policy)
        {
            var decision = await policy.EvaluateAsync(BrainScope.CurrentId(), BrainCapability.ExternalConnector, connectorId, ct);
            if (!decision.Allowed) { return ClaimPromptResult.FromDecision(decision); }
        }

        if (HttpCaller.Current(context) is { } caller && GuestSurface.Is(caller))
        {
            var msg = string.IsNullOrWhiteSpace(connectorId)
                ? "Sign in to claim your workspace and manage external connections."
                : $"Sign in to claim your workspace and manage {connectorId}.";
            return ClaimPromptResult.FromDecision(CapabilityDecision.RequireClaim(BrainCapability.ExternalConnector, msg, connectorId));
        }

        return null;
    }

    private static IResult BadRequestError(string error)
        => Results.Json(new IdentityErrorPayload(error), IdentityJsonContext.Default.IdentityErrorPayload, statusCode: StatusCodes.Status400BadRequest);

    private static IResult Conflict(string error)
        => Results.Json(new IdentityErrorPayload(error), IdentityJsonContext.Default.IdentityErrorPayload, statusCode: StatusCodes.Status409Conflict);

    private static IResult Ambiguous(string connectionId)
        => Conflict($"Connection '{connectionId}' names more than one connector in this brain; specify connectorId or a 3-part connectionKey.");
}
