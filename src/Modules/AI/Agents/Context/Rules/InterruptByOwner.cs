using DigitalBrain.Access;
using DigitalBrain.Rules;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Agents.Context.Rules;

// An interrupt in any agent context stops the agents that list it, so it is the brain owner's or the platform's to raise,
// overwrite or clear (#809; the security posture first, #656). Any other person (a shared-room member, a person of another
// brain), an agent, an app, the guest app and a call with no caller are refused. Guarded is true when the call raises an
// interrupt or displaces a held trusted one.
internal sealed record InterruptByOwner(bool Guarded, string CallerTrust, bool CallerIsOwner) : Rule("ai.context-interrupt-by-owner")
{
    public override bool Broken => Guarded && CallerTrust is not ContextTrust.Platform && !CallerIsOwner;

    public override string Message => "only the brain's owner or the platform sets or clears an agent context interrupt";

    public static bool Raises(ContextEntry entry) => entry.EffectiveTags.Contains(ContextTags.Interrupt);

    public static bool Holds(ContextEntry? held)
        => held is { EffectiveTags: var tags } && tags.Contains(ContextTags.Interrupt)
            && held.Provenance?.Trust is ContextTrust.User or ContextTrust.Platform;

    // The PersonActs shape: a person of this brain, acting directly or through a screen SecurityPosture lists, whose account
    // owns it. Fails closed when no IBrainOwners is registered.
    public static async Task<bool> IsOwner(Caller? caller, DigitalBrain.BrainId brain, IBrainOwners? owners, ILogger? logger = null)
    {
        var owner = await Owns(caller, brain, owners).ConfigureAwait(true);
        // Shadow mode (item 857, step 1a): the stamped predicate is compared and logged; this check still decides.
        return AuthorityShadow.Compare(ShadowSite, owner, Shadow(caller, brain), caller, logger);
    }

    public const string ShadowSite = "ai.context-posture-interrupt";

    // The stamped predicate this check will become: the owner's act, in the brain whose posture it is.
    public static bool Shadow(Caller? caller, DigitalBrain.BrainId brain)
        => caller is not null && caller.Brain == brain && caller.IsOwnerAct(OwnerActs.PostureInterrupt);

    private static async Task<bool> Owns(Caller? caller, DigitalBrain.BrainId brain, IBrainOwners? owners)
    {
        if (owners is null || caller?.Actor is not Actor.Person person || string.IsNullOrEmpty(person.Account) || caller.Brain != brain) { return false; }
        if (caller.Via is { } via && (via.Brain != brain || !SecurityPosture.OwnerSurfaces.Contains(via.Type, StringComparer.Ordinal))) { return false; }
        var owner = await owners.OwnerAccount(brain).ConfigureAwait(true);
        return string.Equals(owner, person.Account, StringComparison.Ordinal);
    }
}
