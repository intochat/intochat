using System.Collections.Concurrent;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections.Integrations;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Identity.Contracts.Entries;

namespace IntoChat.OS.Modules.AI;

internal sealed class BrainKeyAvailability(IAiCredentials credentials, IGrainFactory? grains = null, EdgeAuthority? edge = null)
{
    internal const string ModuleId = "ai";

    private readonly ConcurrentDictionary<(string Brain, string Integration), (bool HasKey, long Version)> _known = new();

    public async Task<(bool HasKey, long Version)> Read(string brainId, AiProvider provider, CancellationToken ct)
    {
        using var own = edge?.Enter(edge.Module(ModuleId, new BrainId(brainId)));
        if (grains is null)
        {
            var hasKey = await credentials.BrainKey(brainId, provider, ct).ConfigureAwait(false) is { Length: > 0 };
            return (hasKey, 0);
        }

        var version = await EntriesVersion(grains, brainId, ct).ConfigureAwait(false);
        var slot = (brainId, AiIntegrations.IdOf(provider));
        if (_known.TryGetValue(slot, out var known) && known.Version == version) { return known; }
        var fresh = (await credentials.BrainKey(brainId, provider, ct).ConfigureAwait(false) is { Length: > 0 }, version);
        if (_known.Count >= 4096) { _known.Clear(); }
        _known[slot] = fresh;
        return fresh;
    }

    private static async Task<long> EntriesVersion(IGrainFactory entries, string brainId, CancellationToken ct)
        => await entries.GetGrain<IBrainEntries>(brainId).Version().WaitAsync(ct).ConfigureAwait(false);
}

internal sealed class BrainAwareCredentials(IAiCredentials deployment, BrainKeyAvailability keys, string brainId) : IAiCredentials
{
    internal IAiCredentials Deployment => deployment;

    public async Task<IntegrationSnapshot> StatusOf(string integrationId, CancellationToken cancellationToken = default)
        => Keyed(integrationId) is { } provider && (await keys.Read(brainId, provider, cancellationToken).ConfigureAwait(false)).HasKey
            ? Ready(integrationId)
            : await deployment.StatusOf(integrationId, cancellationToken).ConfigureAwait(false);

    public async Task<long> GenerationOf(string integrationId, CancellationToken cancellationToken = default)
    {
        var generation = await deployment.GenerationOf(integrationId, cancellationToken).ConfigureAwait(false);
        if (Keyed(integrationId) is not { } provider) { return generation; }
        var (hasKey, version) = await keys.Read(brainId, provider, cancellationToken).ConfigureAwait(false);
        return unchecked((generation * 1_000_003) + (version * 2) + (hasKey ? 1 : 0));
    }

    public Task<ReleasedIntegration> MaterializeAsync(string integrationId, CancellationToken cancellationToken = default)
        => deployment.MaterializeAsync(integrationId, cancellationToken);

    public Task<string> ReleaseSecretAsync(string integrationId, string field, CancellationToken cancellationToken = default)
        => deployment.ReleaseSecretAsync(integrationId, field, cancellationToken);

    public Task<string?> BrainKey(string brain, AiProvider provider, CancellationToken cancellationToken = default)
        => deployment.BrainKey(brain, provider, cancellationToken);

    private static AiProvider? Keyed(string integrationId)
        => AiIntegrations.KeyedProviders.Cast<AiProvider?>().FirstOrDefault(provider => AiIntegrations.IdOf(provider!.Value) == integrationId);

    private static IntegrationSnapshot Ready(string integrationId) => new() { IntegrationId = integrationId, Status = IntegrationStatus.Ready };
}

internal sealed class ProviderPublicEndpoints(Func<AiProvider, string>? resolver = null)
{
    public string Of(AiProvider provider) => resolver?.Invoke(provider) ?? AiIntegrations.DefaultEndpointOf(provider);
}

internal sealed class BrainKeyCredentials(string integrationId, string key) : IAiCredentials
{
    private IntegrationSnapshot Snapshot => new() { IntegrationId = integrationId, Status = IntegrationStatus.Ready };

    public Task<IntegrationSnapshot> StatusOf(string id, CancellationToken cancellationToken = default) => Task.FromResult(Only(id));

    public Task<long> GenerationOf(string id, CancellationToken cancellationToken = default) { Only(id); return Task.FromResult(0L); }

    public Task<ReleasedIntegration> MaterializeAsync(string id, CancellationToken cancellationToken = default)
        => Task.FromResult(new ReleasedIntegration { Snapshot = Only(id), Values = new() { [AiIntegrations.ApiKeyField] = key } });

    public async Task<string> ReleaseSecretAsync(string id, string field, CancellationToken cancellationToken = default)
        => (await MaterializeAsync(id, cancellationToken).ConfigureAwait(false)).Values[field];

    public Task<string?> BrainKey(string brainId, AiProvider provider, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);

    private IntegrationSnapshot Only(string id)
        => id == integrationId ? Snapshot : throw new InvalidOperationException("A brain key credential serves only its own provider.");
}
