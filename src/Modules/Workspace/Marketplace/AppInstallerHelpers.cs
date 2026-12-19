using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.State;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using HostAppRef = IntoChat.OS.Host.Primitives.AppRef;
using Idn = DigitalBrain.Capabilities.Identity;

namespace IntoChat.OS.Modules.Apps;

internal static class AppInstallerHelpers
{
    public static IApp AppIn(IServiceProvider plain, string scope, string name)
    {
        var app = HostAppRef.Of(new BrainId(scope), name);
        return plain.GetService(typeof(INeuronProxies)) is INeuronProxies proxies
            ? proxies.Get<IApp>(app.Neuron)
            : SiloNeurons.Get<IApp>(plain, app.Neuron);
    }

    public static async Task<bool> IsOwnerAsync(ICapabilityBroker? directory, string scope, Caller? caller)
        => directory is not null && caller?.Actor is Actor.Person person && caller.Brain.Value == scope
           && (await (await directory.Identity().ConfigureAwait(true)).Membership(scope, person.Principal).ConfigureAwait(true))?.Role == Idn.MemberRole.Owner;

    public static async Task<(Dictionary<string, string>? Canonical, string? Refusal)> ResolveBindingsAsync(
        IServiceProvider plain, string scope, AppManifest manifest, Dictionary<string, string>? bindings, CancellationToken ct)
    {
        if (bindings is not { Count: > 0 }) { return (null, null); }
        var connections = await SiloNeurons.Get<IConnectionRequests>(plain, IConnectionRequests.Key(scope)).ListConnections().WaitAsync(ct).ConfigureAwait(true);
        var canonical = new Dictionary<string, string>(bindings.Count, StringComparer.Ordinal);
        foreach (var (slotName, id) in bindings)
        {
            if (manifest.Slots.FirstOrDefault(slot => slot.Name == slotName) is not { } slot) { return (null, $"This app has no connection named {slotName}."); }
            var matched = connections.FirstOrDefault(c =>
                (string.Equals(c.Neuron, id, StringComparison.Ordinal) || string.Equals(c.Id, id, StringComparison.Ordinal))
                && string.Equals(c.Status, "connected", StringComparison.Ordinal)
                && (slot.Capability is { } cap ? AppCapabilities.Satisfies(c.Provides, cap) : string.Equals(c.Kind, slot.Connector, StringComparison.Ordinal)));
            if (matched is null) { return (null, $"Choose a {slot.Binds} connection for {slot.Name}."); }
            canonical[slotName] = matched.Neuron;
        }
        return (canonical, null);
    }

    public static async Task GrantAsync(
        IServiceProvider plain, ICapabilityBroker? directory, string appKey, string[]? types, Caller? caller, string ownerOnlyMsg, CancellationToken ct)
    {
        if (types is not { Length: > 0 }) { return; }
        if (caller is null) { throw new UnauthorizedAccessException(ownerOnlyMsg); }
        if (plain?.GetService(typeof(IIdentityClient)) is IIdentityClient identityClient)
        {
            var brain = caller.Brain;
            foreach (var type in types)
            {
                await identityClient.GrantAsOwner(brain.Value, Idn.Grant.Tuple($"brain:{brain.Value}", $"app:{appKey}", HostAppRef.Of(brain, appKey).Key, type)).ConfigureAwait(true);
            }
            return;
        }
        if (directory is null) { throw new UnauthorizedAccessException(ownerOnlyMsg); }
        var grants = await directory.Grants(ct).ConfigureAwait(true);
        foreach (var type in types)
        {
            await grants.GrantAsOwner(new Idn.Grant { AppId = appKey, SemanticTypeId = type, Mode = Idn.GrantMode.Always, WorkspaceId = caller.Brain.Value }, ct).ConfigureAwait(true);
        }
    }

    public static async Task RollBackAsync(
        IServiceProvider plain, ICapabilityBroker? directory, string scope, string name, string appKey, string[]? types, Caller? caller)
    {
        if (directory is not null && caller is not null)
        {
            var grants = await directory.Grants().ConfigureAwait(true);
            foreach (var type in types ?? [])
            {
                try { await grants.RevokeAsOwner(appKey, type, Idn.GrantMode.Always).ConfigureAwait(true); }
                catch (UnauthorizedAccessException) { break; }
            }
        }
        await AppIn(plain, scope, name).Delete().ConfigureAwait(true);
    }

    public static async Task RecordAppInstallationAsync(
        IServiceProvider plain, string scope, string name, AppBundle bundle, AppOrigin origin, Dictionary<string, string>? bindings, CancellationToken ct)
    {
        if (plain.GetService(typeof(IInstallationStore)) is not IInstallationStore ledger) { return; }
        var cas = plain.GetService(typeof(ICapabilityCas)) as ICapabilityCas ?? new BrainCasStoreAdapter(plain.GetService(typeof(IBrainCasStore)) as IBrainCasStore);
        var casHash = await cas.PutAsync(scope, JsonSerializer.SerializeToUtf8Bytes(bundle, WorkspaceJsonContext.Default.AppBundle), ct).ConfigureAwait(true);
        var req = CapabilityRequirements.Of(bundle.Manifest);
        var hasReq = req.SemanticTypes.Length + req.Connectors.Length + req.Secrets.Length + req.Capabilities.Length > 0;
        _ = await ledger.Write(new Installation(new CapabilityRef(origin.Publisher, origin.Name), CapabilityKind.App, bundle.Version,
            AppPublicationDigest.Of(bundle), casHash, req, bindings is { Count: > 0 } ? StringEntry.From(bindings) : [], true,
            DateTimeOffset.UtcNow, name, bundle.Manifest.Title, hasReq ? AppConsent.Of(req.ToAppRequirements()) : null, origin.Source), ct).ConfigureAwait(true);
    }

    public static async Task<ExperienceInstallOutcome> WriteExperienceInstallationAsync(
        IServiceProvider plain, ICapabilityBroker? directory, string scope, ExperienceBundle bundle, string approvedSha256,
        Caller? activeCaller, string ownerOnlyMsg, CancellationToken ct)
    {
        var experienceId = bundle.Manifest.ExperienceId;
        var computedSha = bundle.ComputeSha256();
        if (!string.Equals(bundle.Sha256, computedSha, StringComparison.OrdinalIgnoreCase) || !string.Equals(bundle.Manifest.Sha256, computedSha, StringComparison.OrdinalIgnoreCase))
        { return ExperienceInstallOutcome.Refused(experienceId, $"Experience bundle '{experienceId}' failed SHA-256 integrity verification."); }
        if (string.IsNullOrWhiteSpace(approvedSha256)) { return ExperienceInstallOutcome.NeedsConsent(experienceId, computedSha, bundle.RequiredContracts ?? []); }
        if (!string.Equals(approvedSha256.Trim(), computedSha, StringComparison.OrdinalIgnoreCase))
        { return ExperienceInstallOutcome.Refused(experienceId, $"SHA-256 digest mismatch for '{experienceId}': approved '{approvedSha256}', expected '{computedSha}'."); }
        if (directory is not null && !await IsOwnerAsync(directory, scope, activeCaller).ConfigureAwait(true))
        { return ExperienceInstallOutcome.Refused(experienceId, ownerOnlyMsg); }
        if (plain.GetService(typeof(IInstallationStore)) is not IInstallationStore ledger)
        { return ExperienceInstallOutcome.Refused(experienceId, "The installation ledger is unavailable in this host."); }
        var id = CapabilityRef.Parse(SkillIdentityMigration.NormalizeId(experienceId));
        var cas = plain.GetService(typeof(ICapabilityCas)) as ICapabilityCas ?? new BrainCasStoreAdapter(plain.GetService(typeof(IBrainCasStore)) as IBrainCasStore);
        var casHash = await cas.PutAsync(scope, JsonSerializer.SerializeToUtf8Bytes(bundle, MarketplaceContractsJson.Default.ExperienceBundle), ct).ConfigureAwait(true);
        _ = await ledger.Write(new Installation(id, SkillIdentityMigration.TryMigrateLegacyId(experienceId, out _) ? CapabilityKind.Skill : CapabilityKind.Experience,
            bundle.Manifest.Version, computedSha, casHash, CapabilityRequirements.Of(null, bundle.RequiredContracts ?? [], bundle.ScreenAppKeys ?? []),
            [], true, DateTimeOffset.UtcNow, id.Slug, bundle.Manifest.Title, computedSha), ct).ConfigureAwait(true);
        return ExperienceInstallOutcome.Installed(experienceId, computedSha,
            [.. (bundle.Scripts ?? []).Where(static s => !string.IsNullOrWhiteSpace(s.ScriptId)).Select(static s => s.ScriptId)],
            [.. bundle.ScreenAppKeys ?? []], []);
    }
}
