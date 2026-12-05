using DigitalBrain;
using DigitalBrain.Access;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Settings;

// The webhooks tunnel switch is machine-wide, so it is the install owner's: a person (never an agent or app acting for them)
// acting in the install's home brain and owning it, directly or through one of the shipped owner screens, Settings > Connections
// among them. Everyone else is refused, the owner acting in another brain too, and a call with no caller or no owner directory
// fails closed.
public static class WebhooksTunnelOwner
{
    public const string ShadowSite = "webhooks.tunnel";

    // The screens through which the owner may flip it: Settings, its Connections page where the switch lives, and the other owner
    // screens of SecurityPosture and file sharing.
    public static readonly string[] Surfaces = ["app.settings", "settings.connections", "settings.general", "chat.workspace", "app.files"];

    public static async Task<bool> IsOwner(Caller? caller, BrainId home, IBrainOwners? owners, ILogger? logger = null)
    {
        var owner = await Owns(caller, home, owners).ConfigureAwait(true);
        // Shadow mode (item 857, step 1a): the stamped predicate is compared and logged; this check still decides.
        return AuthorityShadow.Compare(ShadowSite, owner, Shadow(caller, home), caller, logger);
    }

    // The stamped predicate this check will become: the owner's act, in the install's home brain.
    public static bool Shadow(Caller? caller, BrainId home)
        => caller is not null && caller.Brain == home && caller.IsOwnerAct(OwnerActs.WebhooksTunnel);

    private static async Task<bool> Owns(Caller? caller, BrainId home, IBrainOwners? owners)
    {
        if (owners is null || caller?.Actor is not Actor.Person person || string.IsNullOrEmpty(person.Account) || caller.Brain != home) { return false; }
        if (caller.Via is { } via && (via.Brain != caller.Brain || !Surfaces.Contains(via.Type, StringComparer.Ordinal))) { return false; }
        var owner = await owners.OwnerAccount(home).ConfigureAwait(true);
        return string.Equals(owner, person.Account, StringComparison.Ordinal);
    }
}
