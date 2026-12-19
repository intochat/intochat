using DigitalBrain;
using DigitalBrain.Access;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Settings;

public static class WebhooksTunnelOwner
{
    public const string ShadowSite = "webhooks.tunnel";

    public static readonly string[] Surfaces = ["app.settings", "chat.workspace", "app.files"];

    public static async Task<bool> IsOwner(Caller? caller, BrainId home, IBrainOwners? owners, ILogger? logger = null)
    {
        var owner = await Owns(caller, home, owners).ConfigureAwait(true);
        return AuthorityShadow.Compare(ShadowSite, owner, Shadow(caller, home), caller, logger);
    }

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
