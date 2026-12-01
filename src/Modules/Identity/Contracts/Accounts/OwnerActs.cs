namespace IntoChat.OS.Modules.Identity.Contracts.Accounts;

// The owner acts the brain's existing owner checks guard, by name: what Caller.IsOwnerAct is asked, and what a declared
// [OwnerDelegate(Acts = ...)] may list. Identity names them; the predicate itself is the framework's.
public static class OwnerActs
{
    // Creating, revoking and listing a brain's shares, and adding or removing friends (PersonActs.Require).
    public const string Share = "files.share";

    // Raising, overwriting or clearing an agent context's interrupt, the security posture's Stop Ino and Resume among them (InterruptByOwner).
    public const string Interrupt = "ai.context-interrupt";

    // Turning the machine-wide webhooks tunnel on or off in Settings > Connections (WebhooksTunnelOwner).
    public const string WebhooksTunnel = "webhooks.tunnel";
}
