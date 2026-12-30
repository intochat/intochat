using Google.Software.Calendar.Contracts;
using Google.Software.Drive.Internal;
using IntoChat.Host.Http.OAuth;
using IntoChat.Sdk.Connectors.Http;
using Orleans;

namespace IntoChat.Kernel.Connections;

internal sealed class OrleansConnectionTokenProvider(IGrainFactory grains) : IConnectionTokenProvider
{
    public async ValueTask<string?> ResolveAccessTokenAsync(
        BrainId brain,
        string connectorId,
        string[]? requiredScopes,
        bool forceRefresh,
        CancellationToken ct = default)
    {
        if (string.Equals(connectorId, "google", StringComparison.OrdinalIgnoreCase))
        {
            var grain = grains.GetGrain<IGoogleConnection>($"{brain.Value}/google/default");
            return await grain.GetAccessTokenAsync(requiredScopes, forceRefresh, ct);
        }

        if (string.Equals(connectorId, "google-calendar", StringComparison.OrdinalIgnoreCase))
        {
            var grain = grains.GetGrain<IGoogleCalendarConnection>($"{brain.Value}/google-calendar/default");
            return await grain.GetAccessTokenAsync(requiredScopes, forceRefresh, ct);
        }

        return null;
    }
}

[GenerateSerializer, Alias("oauth.pending-login-record")]
internal sealed record OAuthPendingLoginRecord(
    [property: Id(0)] string ConnectionKey,
    [property: Id(1)] string AuthMethodId,
    [property: Id(2)] string CodeVerifier,
    [property: Id(3)] string? Target,
    [property: Id(4)] string OwnerPrincipal,
    [property: Id(5)] string OwnerBrain,
    [property: Id(6)] DateTimeOffset ExpiresAt);

internal interface IOAuthPendingLoginGrain : IGrainWithStringKey
{
    Task<bool> TryStoreAsync(string state, OAuthPendingLoginRecord login, int capacity, DateTimeOffset now);
    Task<OAuthPendingLoginRecord?> TryClaimAsync(string state, DateTimeOffset now);
}

[GrainType("oauth.pending-login")]
internal sealed class OAuthPendingLoginGrain : Grain, IOAuthPendingLoginGrain
{
    private readonly Dictionary<string, OAuthPendingLoginRecord> _pending = new(StringComparer.Ordinal);

    public Task<bool> TryStoreAsync(string state, OAuthPendingLoginRecord login, int capacity, DateTimeOffset now)
    {
        foreach (var expired in _pending.Where(p => p.Value.ExpiresAt <= now).Select(p => p.Key).ToArray())
        {
            _pending.Remove(expired);
        }

        if (_pending.Count >= capacity)
        {
            return Task.FromResult(false);
        }

        _pending[state] = login;
        return Task.FromResult(true);
    }

    public Task<OAuthPendingLoginRecord?> TryClaimAsync(string state, DateTimeOffset now)
    {
        if (!_pending.TryGetValue(state, out var pending) || pending.ExpiresAt <= now)
        {
            return Task.FromResult<OAuthPendingLoginRecord?>(null);
        }

        _pending.Remove(state);
        return Task.FromResult<OAuthPendingLoginRecord?>(pending);
    }
}

internal sealed class OrleansOAuthPendingLoginStore(IGrainFactory grains) : IOAuthPendingLoginStore
{
    public async ValueTask<bool> TryStoreAsync(string state, PendingLogin login, int capacity, DateTimeOffset now, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var grain = grains.GetGrain<IOAuthPendingLoginGrain>("global");
        var record = new OAuthPendingLoginRecord(
            login.ConnectionKey,
            login.AuthMethodId,
            login.CodeVerifier,
            login.Target,
            login.OwnerPrincipal,
            login.OwnerBrain,
            login.ExpiresAt);
        return await grain.TryStoreAsync(state, record, capacity, now).WaitAsync(ct);
    }

    public async ValueTask<PendingLogin?> TryClaimAsync(string state, DateTimeOffset now, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var grain = grains.GetGrain<IOAuthPendingLoginGrain>("global");
        var record = await grain.TryClaimAsync(state, now).WaitAsync(ct);
        if (record is null)
        {
            return null;
        }

        return new PendingLogin(
            record.ConnectionKey,
            record.AuthMethodId,
            record.CodeVerifier,
            record.Target,
            record.OwnerPrincipal,
            record.OwnerBrain,
            record.ExpiresAt);
    }
}
