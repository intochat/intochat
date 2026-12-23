using DigitalBrain;
using IntoChat.Access;
using IntoChat.Brains;
using IntoChat.Capabilities;
using IntoChat.Capabilities.Connections;
using IntoChat.Capabilities.Connections.Connectors;
using IntoChat.Components;
using IntoChat.Host.Http.OAuth;
using IntoChat.Host.Orleans;
using IntoChat.Capabilities.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules.Identity.Connections;

internal sealed class ConnectionBindings(
    AuthorityNeurons neurons,
    IIdentityClient identity,
    ICallerAmbient callers,
    CallerAuthority edge) : IConnectionBindings
{
    public async ValueTask<bool> IsBound(string connectionKey, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (callers.Current is not { } caller || caller.AppKey is not { } app || caller.For is not { } person) { return false; }

        var callerBrain = caller.Brain.Value;
        var parsed = ConnectionKeys.Parse(connectionKey);
        var connectionBrain = parsed.BrainId;
        if ((await identity.Membership(callerBrain, person.Principal))?.AccountId != person.Account) { return false; }
        if (await identity.OwnerOfBrain(connectionBrain) is not { } account
            || (await identity.Membership(callerBrain, account.OwnerPrincipalId))?.AccountId != account.AccountId) { return false; }

        return await edge.AsKernel(new BrainId(connectionBrain), () => CheckConnectionGrantAsync(
            connectionKey, callerBrain, app)).ConfigureAwait(false);
    }

    private Task<bool> CheckConnectionGrantAsync(
        string connectionKey, string callerBrain, string app)
    {
        var connection = neurons.Connection(connectionKey);
        return BrainKey.BelongsTo(app, callerBrain)
            ? connection.IsSharedWith(AppPrincipal.Id(app))
            : connection.IsSharedInto(callerBrain, app);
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

    public static Task<string?> UnavailableError(IServiceProvider services, string connectorId, string? authMethodId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var connector = services.GetRequiredService<IReadOnlyList<ConnectorDefinition>>()
            .FirstOrDefault(c => string.Equals(c.Id, connectorId, StringComparison.Ordinal));
        if (connector is null) { return Task.FromResult<string?>(null); }

        if (!string.IsNullOrWhiteSpace(authMethodId)
            && connector.OAuthMethods.FirstOrDefault(m => string.Equals(m.Id, authMethodId, StringComparison.Ordinal)) is { } oauth)
        {
            var config = services.GetService<global::Microsoft.Extensions.Configuration.IConfiguration>();
            var id = config?.IntegrationValue(oauth.IntegrationId, oauth.ClientIdField);
            var secret = config?.IntegrationValue(oauth.IntegrationId, oauth.ClientSecretField);
            if (string.IsNullOrWhiteSpace(id) || (!oauth.PublicClient && string.IsNullOrWhiteSpace(secret)))
            {
                return Task.FromResult<string?>($"Authentication method '{authMethodId}' for connector '{connectorId}' is not configured by this deployment.");
            }
        }

        return Task.FromResult<string?>(null);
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
