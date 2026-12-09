using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

// Sharing is a person's act. The caller the kernel stamped must be a person (not an app, an agent, a module or a
// scheduler), acting directly or through a shipped screen of their own brain, in a brain their account owns.
internal static class PersonActs
{
    // Neuron types of shipped surfaces a person may act through. A unit or any other neuron is refused.
    public static readonly string[] Surfaces = ["files.browser", "app.settings"];

    public static async Task<(string Account, BrainId Brain)> Require(Caller? caller, IBrainOwners owners, ILogger? logger = null)
    {
        var account = await Admits(caller, owners).ConfigureAwait(true);
        // Shadow mode (item 857, step 1a): the stamped predicate is compared and logged; this check still decides.
        AuthorityShadow.Compare(ShadowSite, account is not null, caller?.IsOwnerAct(OwnerActs.Share) == true, caller, logger);
        return account is not null ? (account, caller!.Brain) : throw Refused();
    }

    public const string ShadowSite = "workspace.person-acts";

    // The account that acts, or null when this caller may not.
    internal static async Task<string?> Admits(Caller? caller, IBrainOwners owners)
    {
        if (caller?.Actor is not Actor.Person person || string.IsNullOrEmpty(person.Account)) { return null; }
        // Via is the neuron whose proxy carried the person's call: none when they act directly or through the relay of
        // their own brain (a call made between brains carries no neuron of its own), otherwise it must be a listed screen.
        if (caller.Via is { } via && (via.Brain != caller.Brain || !Surfaces.Contains(via.Type, StringComparer.Ordinal))) { return null; }

        var owner = await owners.OwnerAccount(caller.Brain).ConfigureAwait(true);
        return string.Equals(owner, person.Account, StringComparison.Ordinal) ? person.Account : null;
    }

    // The files module acting in its own brain: how a neuron reaches its brain's other neurons and storage while the
    // call it is serving was made by a person of another brain.
    public static IDisposable? AsFilesModule(IServiceProvider services, BrainId brain)
    {
        var edge = (EdgeAuthority?)services.GetService(typeof(EdgeAuthority));
        return edge?.Enter(edge.Module(FilesModule, brain));
    }

    public const string FilesModule = "apps.files";

    // One message for every refusal: it tells a caller nothing about which shares exist.
    public static UnauthorizedAccessException Refused() => FriendRelay.Refused();
}

internal sealed class IdentityBrainOwners(IServiceProvider services) : IBrainOwners
{
    public async Task<string?> OwnerAccount(BrainId brain, CancellationToken cancellationToken = default)
        => (await ResolveAccountAsync(brain, cancellationToken).ConfigureAwait(false))?.AccountId;

    public async Task<(string Principal, string Account)?> OwnerIdentity(BrainId brain, CancellationToken cancellationToken = default)
    {
        var owner = await ResolveAccountAsync(brain, cancellationToken).ConfigureAwait(false);
        return owner is not null && !string.IsNullOrWhiteSpace(owner.OwnerPrincipalId) && !string.IsNullOrWhiteSpace(owner.AccountId)
            ? (owner.OwnerPrincipalId, owner.AccountId)
            : null;
    }

    private async Task<Account?> ResolveAccountAsync(BrainId brain, CancellationToken cancellationToken)
    {
        if (services.GetService(typeof(IIdentityClient)) is IIdentityClient direct)
        {
            return await direct.OwnerOfBrain(brain.Value).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        var broker = (ICapabilityBroker?)services.GetService(typeof(ICapabilityBroker));
        if (broker is null) { return null; }
        var identity = await broker.Identity(cancellationToken).ConfigureAwait(false);
        return await identity.OwnerOfBrain(brain.Value, cancellationToken).ConfigureAwait(false);
    }
}
