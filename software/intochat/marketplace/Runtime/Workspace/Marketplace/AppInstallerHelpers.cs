using IntoChat.Access;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Sandbox.Apps;
using HostAppRef = IntoChat.Sdk.Sandbox.Primitives.AppRef;
using Idn = IntoChat.Sdk.Identity;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;

internal static class AppInstallerHelpers
{
    public static IApp AppIn(INeuronProxies proxies, string scope, string name)
        => proxies.Get<IApp>(HostAppRef.Of(new BrainId(scope), name).Neuron);

    public static async Task<bool> IsOwnerAsync(Idn.IIdentity? directory, string scope, Caller? caller)
        => directory is not null && caller?.Actor is Actor.Person person && caller.Brain.Value == scope
           && (await directory.Membership(scope, person.Principal).ConfigureAwait(true))?.Role == Idn.MemberRole.Owner;

    public static async Task<(Dictionary<string, string>? Canonical, string? Refusal)> ResolveBindingsAsync(
        INeuronProxies proxies, string scope, SoftwareScreenSpec manifest, Dictionary<string, string>? bindings, CancellationToken ct)
    {
        if (bindings is not { Count: > 0 }) { return (null, null); }
        var connections = await proxies.Get<IConnectionRequests>(IConnectionRequests.Key(scope)).ListConnections().WaitAsync(ct).ConfigureAwait(true);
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
        AppInstallerPorts ports, string appKey, string[]? types, Caller? caller, string ownerOnlyMsg, CancellationToken ct)
    {
        if (types is not { Length: > 0 }) { return; }
        if (caller is null) { throw new UnauthorizedAccessException(ownerOnlyMsg); }
        if (ports.IdentityClient is { } identityClient)
        {
            var brain = caller.Brain;
            foreach (var type in types)
            {
                await identityClient.GrantAsOwner(brain.Value, Idn.Grant.Tuple($"brain:{brain.Value}", $"app:{appKey}", HostAppRef.Of(brain, appKey).Key, type)).ConfigureAwait(true);
            }
            return;
        }
        if (ports.Grants is not { } grants) { throw new UnauthorizedAccessException(ownerOnlyMsg); }
        foreach (var type in types)
        {
            await grants.GrantAsOwner(new Idn.Grant { AppId = appKey, SemanticTypeId = type, Mode = Idn.GrantMode.Always, WorkspaceId = caller.Brain.Value }, ct).ConfigureAwait(true);
        }
    }

    public static async Task RollBackAsync(
        AppInstallerPorts ports, string scope, string name, string appKey, string[]? types, Caller? caller)
    {
        if (ports.Grants is { } grants && caller is not null)
        {
            foreach (var type in types ?? [])
            {
                try { await grants.RevokeAsOwner(appKey, type, Idn.GrantMode.Always).ConfigureAwait(true); }
                catch (UnauthorizedAccessException) { break; }
            }
        }
        await AppIn(ports.Proxies, scope, name).Delete().ConfigureAwait(true);
    }

    public static Task RecordAppInstallationAsync(
        AppInstallerPorts ports, string scope, SoftwareAppPackage bundle, AppOrigin origin, Dictionary<string, string>? bindings, CancellationToken ct)
    {
        _ = ports;
        _ = scope;
        _ = bundle;
        _ = origin;
        _ = bindings;
        _ = ct;
        return Task.CompletedTask;
    }
}
