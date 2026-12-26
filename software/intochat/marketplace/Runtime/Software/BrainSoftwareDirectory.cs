using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Tools;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Marketplace.Runtime.Software;

[GenerateSerializer, Alias("software.brain-state")]
internal sealed record BrainSoftwareState
{
    [Id(0)] public Dictionary<string, BrainSoftwareEntry> Entries { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

internal interface IBrainSoftwareGrain : IBrainSoftware, IGrainWithStringKey;

[GrainType("brain.software")]
[OwnerSurface]
[Publishes(typeof(SoftwareInstalled))]
[Publishes(typeof(SoftwareUninstalled))]
[Publishes(typeof(SoftwareOverrideChanged))]
internal sealed class BrainSoftwareDirectory(
    [PersistentState("brain-software", "brain-state")] IPersistentState<BrainSoftwareState> state,
    ISoftwareRegistry registry,
    TimeProvider clock) : Neuron<BrainSoftwareState>(state), IBrainSoftwareGrain
{
    static BrainSoftwareDirectory()
    {
        RuntimeProtocol.Register(SoftwareManifestJsonContext.Default);
        RuntimeProtocol.Register(BrainSoftwareJsonContext.Default);
    }

    public Task<BrainSoftwareEntry[]> ListAsync(CancellationToken ct = default)
    {
        _ = this.RequireSameBrain();
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(State.Entries.Values.OrderBy(static e => e.Id.FullName, StringComparer.Ordinal).ToArray());
    }

    public Task<BrainSoftwareEntry?> GetAsync(SoftwareId id, CancellationToken ct = default)
    {
        _ = this.RequireSameBrain();
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(State.Entries.GetValueOrDefault(id.FullName));
    }

    public async Task<BrainSoftwareEntry> InstallAsync(SoftwareId id, SoftwareOverride? @override = null, CancellationToken ct = default)
    {
        _ = this.RequireSameBrain();
        ct.ThrowIfCancellationRequested();
        var descriptor = registry.Find(id)
            ?? throw new KeyNotFoundException($"Software '{id}' is not available in the host registry.");

        var entry = new BrainSoftwareEntry(
            descriptor.Id,
            descriptor.Version,
            descriptor.MerkleRootCid,
            @override ?? new SoftwareOverride(descriptor.Id),
            clock.GetUtcNow());

        var next = new Dictionary<string, BrainSoftwareEntry>(State.Entries, StringComparer.OrdinalIgnoreCase)
        {
            [descriptor.Id.FullName] = entry
        };

        await Save(State with { Entries = next }, new SoftwareInstalled(entry.Id, entry.Version, entry.MerkleRootCid)).ConfigureAwait(true);
        return entry;
    }

    public async Task<bool> UninstallAsync(SoftwareId id, CancellationToken ct = default)
    {
        _ = this.RequireSameBrain();
        ct.ThrowIfCancellationRequested();
        if (!State.Entries.ContainsKey(id.FullName)) { return false; }

        var next = new Dictionary<string, BrainSoftwareEntry>(State.Entries, StringComparer.OrdinalIgnoreCase);
        _ = next.Remove(id.FullName);

        await Save(State with { Entries = next }, new SoftwareUninstalled(id)).ConfigureAwait(true);
        return true;
    }

    public async Task<BrainSoftwareEntry> ApplyOverrideAsync(SoftwareOverride nextOverride, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(nextOverride);
        _ = this.RequireSameBrain();
        ct.ThrowIfCancellationRequested();
        if (!State.Entries.TryGetValue(nextOverride.Id.FullName, out var current))
        {
            throw new KeyNotFoundException($"Software '{nextOverride.Id}' is not installed.");
        }

        var updated = current with { Override = nextOverride };
        var next = new Dictionary<string, BrainSoftwareEntry>(State.Entries, StringComparer.OrdinalIgnoreCase)
        {
            [nextOverride.Id.FullName] = updated
        };

        await Save(State with { Entries = next }, new SoftwareOverrideChanged(nextOverride.Id)).ConfigureAwait(true);
        return updated;
    }
}
