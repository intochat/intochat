using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Components;
using DigitalBrain.Runtime.Http.Connections.OAuth;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Grants;
using IntoChat.OS.Modules.Identity.Integrations;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Identity.Connections;

internal sealed class ConnectionBindings(
    AuthorityNeurons neurons,
    IIdentityClient identity,
    ICallerAmbient callers,
    EdgeAuthority edge,
    IServiceProvider? services = null) : IConnectionBindings
{
    public async ValueTask<bool> IsBound(string connectionKey, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (callers.Current is not { } caller || CapabilityGrantPolicy.AppOf(caller) is not { } app || caller.For is not { } person) { return false; }

        var callerBrain = caller.Brain.Value;
        var parsed = ConnectionKeys.Parse(connectionKey);
        var connectionBrain = parsed.BrainId;
        if ((await identity.Membership(callerBrain, person.Principal))?.AccountId != person.Account) { return false; }
        if (await identity.OwnerOfBrain(connectionBrain) is not { } account
            || (await identity.Membership(callerBrain, account.OwnerPrincipalId))?.AccountId != account.AccountId) { return false; }

        return await edge.AsKernel(new BrainId(connectionBrain), () => CheckConnectionGrantOrOfferAsync(
            connectionKey, parsed.BrainId, parsed.ConnectorId, parsed.ConnectionId, callerBrain, app, person.Account, cancellationToken)).ConfigureAwait(false);
    }

    private async Task<bool> CheckConnectionGrantOrOfferAsync(
        string connectionKey, string parsedBrainId, string parsedConnectorId, string parsedConnectionId,
        string callerBrain, string app, string personAccount, CancellationToken ct)
    {
        var connection = neurons.Connection(connectionKey);
        var shared = BrainKey.BelongsTo(app, callerBrain)
            ? await connection.IsSharedWith(AppPrincipal.Id(app))
            : await connection.IsSharedInto(callerBrain, app);
        if (shared || services is null) { return shared; }

        try
        {
            var offersId = new NeuronId(new BrainId(parsedBrainId), "component.offers", IOffers.DefaultKey);
            var resource = new NeuronId(new BrainId(parsedBrainId), parsedConnectorId, $"connection/{parsedConnectorId}/{parsedConnectionId}");
            return await SiloNeurons.Get<IOffers>(services, offersId).RoleOf(resource, personAccount, ct) is not null;
        }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException) { return false; }
    }
}

internal sealed record LoginStart(Uri? Url, bool Conflict, string? Error);

internal static class ConnectionLogin
{
    public static Task<LoginStart> StartAsync(IServiceProvider services, string brainId, string connectionId, string connectorId, string authMethodId, string? target, CancellationToken ct)
        => StartAsync(services, brainId, connectionId, connectorId, authMethodId, target, request: null, ct);

    public static async Task<LoginStart> StartAsync(IServiceProvider services, string brainId, string connectionId, string connectorId, string authMethodId, string? target, HttpRequest? request, CancellationToken ct)
    {
        var neurons = services.GetRequiredService<AuthorityNeurons>();
        if (await UnavailableError(services, connectorId, authMethodId, ct) is { } unavailable) { return new(null, true, unavailable); }
        var key = ConnectionKeys.For(brainId, connectorId, connectionId);
        try
        {
            _ = neurons.CallerConnection<IConnection>(services, key);
            return new(await services.GetRequiredService<OAuthLoginFlow>().StartAsync(key, authMethodId, target, request, ct), false, null);
        }
        catch (ArgumentException error) { return new(null, false, error.Message); }
        catch (InvalidOperationException error) { return new(null, true, error.Message); }
    }

    public static Task<string?> UnavailableError(IServiceProvider services, string connectorId, CancellationToken ct)
        => UnavailableError(services, connectorId, authMethodId: null, ct);

    public static async Task<string?> UnavailableError(IServiceProvider services, string connectorId, string? authMethodId, CancellationToken ct)
    {
        var connector = services.GetRequiredService<IReadOnlyList<ConnectorDefinition>>()
            .FirstOrDefault(c => string.Equals(c.Id, connectorId, StringComparison.Ordinal));
        if (connector is null) { return null; }

        var catalog = await services.GetRequiredService<ConnectorCatalog>().ListAsync(ct);
        var entry = catalog.FirstOrDefault(e => string.Equals(e.Id, connectorId, StringComparison.Ordinal));
        if (entry is null) { return $"Connector '{connectorId}' is not offered by this deployment."; }

        if (!string.IsNullOrWhiteSpace(authMethodId)
            && connector.AuthMethods.Contains(authMethodId, StringComparer.Ordinal)
            && !entry.AvailableAuthMethods.Contains(authMethodId, StringComparer.Ordinal))
        {
            return $"Authentication method '{authMethodId}' for connector '{connectorId}' is not configured by this deployment.";
        }

        return null;
    }
}

internal sealed class OsOAuthDeviceGrantAcceptor(AuthorityNeurons neurons) : IOAuthDeviceGrantAcceptor
{
    public Task<ConnectionView> AcceptGrantAsync(string connectionKey, OAuthGrant grant, CancellationToken ct = default)
        => neurons.ConnectionInbound(connectionKey).AcceptGrant(grant);
}

internal sealed class OsOAuthDeviceAuthorizationGate(IBrainCapabilityPolicy? capabilityPolicy = null) : IOAuthDeviceAuthorizationGate
{
    public async ValueTask AuthorizeAsync(BrainId brainId, string connectorId, CancellationToken ct = default)
    {
        if (capabilityPolicy is null) { return; }
        var decision = await capabilityPolicy.EvaluateAsync(brainId.Value, BrainCapability.ExternalConnector, connectorId, ct).ConfigureAwait(false);
        if (!decision.Allowed) { throw new ClaimRequiredException(decision); }
    }
}
