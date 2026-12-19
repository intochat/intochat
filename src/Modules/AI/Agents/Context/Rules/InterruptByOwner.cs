using DigitalBrain.Access;
using DigitalBrain.Rules;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Agents.Context.Rules;

internal sealed record InterruptByOwner(bool Guarded, string CallerTrust, bool CallerIsOwner) : Rule("ai.context-interrupt-by-owner")
{
    public const string ShadowSite = "ai.context-interrupt";

    public override bool Broken => Guarded && CallerTrust is not ContextTrust.Platform && !CallerIsOwner;

    public override string Message => "only the brain's owner or the platform sets or clears an agent context interrupt";

    public static bool Raises(ContextEntry entry) => entry.EffectiveTags.Contains(ContextTags.Interrupt);

    public static bool Holds(ContextEntry? held)
        => held is { EffectiveTags: var tags }
            && tags.Contains(ContextTags.Interrupt)
            && held.Provenance?.Trust is ContextTrust.User or ContextTrust.Platform;

    public static async Task<bool> IsOwner(Caller? caller, DigitalBrain.BrainId brain, IBrainOwners? owners, ILogger? logger = null)
    {
        var owner = await Owns(caller, brain, owners).ConfigureAwait(true);
        return AuthorityShadow.Compare(ShadowSite, owner, Shadow(caller, brain), caller, logger);
    }

    public static bool Shadow(Caller? caller, DigitalBrain.BrainId brain)
        => caller is not null && caller.Brain == brain && caller.IsOwnerAct(OwnerActs.Interrupt);

    private static async Task<bool> Owns(Caller? caller, DigitalBrain.BrainId brain, IBrainOwners? owners)
    {
        if (owners is null || caller?.Actor is not Actor.Person person || string.IsNullOrEmpty(person.Account) || caller.Brain != brain)
        {
            return false;
        }

        if (caller.Via is { } via && (via.Brain != brain || !SecurityPosture.OwnerSurfaces.Contains(via.Type, StringComparer.Ordinal)))
        {
            return false;
        }

        var owner = await owners.OwnerAccount(brain).ConfigureAwait(true);
        return string.Equals(owner, person.Account, StringComparison.Ordinal);
    }
}
