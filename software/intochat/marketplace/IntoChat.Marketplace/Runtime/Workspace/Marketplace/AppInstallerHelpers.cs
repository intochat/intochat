using IntoChat.Access;
using IntoChat.Capabilities.Connections.Requests;
using IntoChat.Capabilities.Identity;
using IntoChat.Host.Orleans;
using IntoChat.State;
using HostAppRef = IntoChat.Host.Primitives.AppRef;
using Idn = IntoChat.Capabilities.Identity;

namespace IntoChat.Modules.Apps;

internal static class AppInstallerHelpers
{
    public static IApp AppIn(IServiceProvider plain, string scope, string name)
    {
        var app = HostAppRef.Of(new BrainId(scope), name);
        return plain.GetService(typeof(INeuronProxies)) is INeuronProxies proxies
            ? proxies.Get<IApp>(app.Neuron)
            : SiloNeurons.Get<IApp>(plain, app.Neuron);
    }

    public static async Task<bool> IsOwnerAsync(Idn.IIdentity? directory, string scope, Caller? caller)
        => directory is not null && caller?.Actor is Actor.Person person && caller.Brain.Value == scope
           && (await directory.Membership(scope, person.Principal).ConfigureAwait(true))?.Role == Idn.MemberRole.Owner;

    public static async Task<(Dictionary<string, string>? Canonical, string? Refusal)> ResolveBindingsAsync(
        IServiceProvider plain, string scope, SoftwareScreenSpec manifest, Dictionary<string, string>? bindings, CancellationToken ct)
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
        IServiceProvider plain, string appKey, string[]? types, Caller? caller, string ownerOnlyMsg, CancellationToken ct)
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
        if (plain?.GetService(typeof(Idn.IGrants)) is not Idn.IGrants grants) { throw new UnauthorizedAccessException(ownerOnlyMsg); }
        foreach (var type in types)
        {
            await grants.GrantAsOwner(new Idn.Grant { AppId = appKey, SemanticTypeId = type, Mode = Idn.GrantMode.Always, WorkspaceId = caller.Brain.Value }, ct).ConfigureAwait(true);
        }
    }

    public static async Task RollBackAsync(
        IServiceProvider plain, string scope, string name, string appKey, string[]? types, Caller? caller)
    {
        if (plain?.GetService(typeof(Idn.IGrants)) is Idn.IGrants grants && caller is not null)
        {
            foreach (var type in types ?? [])
            {
                try { await grants.RevokeAsOwner(appKey, type, Idn.GrantMode.Always).ConfigureAwait(true); }
                catch (UnauthorizedAccessException) { break; }
            }
        }
        await AppIn(plain!, scope, name).Delete().ConfigureAwait(true);
    }

    public static async Task RecordAppInstallationAsync(
        IServiceProvider plain, string scope, SoftwareAppPackage bundle, AppOrigin origin, Dictionary<string, string>? bindings, CancellationToken ct)
    {
        _ = origin;
        _ = bindings;
        if (plain.GetService(typeof(IBrainCasStore)) is IBrainCasStore cas)
        {
            _ = await cas.PutContentAsync(new BrainId(scope), JsonSerializer.SerializeToUtf8Bytes(bundle, WorkspaceJsonContext.Default.SoftwareAppPackage), ct).ConfigureAwait(true);
        }
    }
}
