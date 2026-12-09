namespace IntoChat.OS.Modules.Identity.Contracts.Accounts;

// The one local-development switch at the edge. Off in every published host; an Aspire run mode turns it on
// (AuthPosture) so loopback agents (editors, MCP clients) act as the owner without a presence token.
// It never widens transport: the host still refuses to bind beyond loopback under Open posture.
public sealed class EdgeOptions
{
    public const string SectionName = "IntoChatOS:Edge";

    public bool TrustLoopbackAgents { get; set; }
}

// How an EdgeSession's caller was proved. Ordered by the registered proofs; the first one that answers wins.
public static class CallerProofKinds
{
    public const string Cookie = "cookie";
    public const string Basic = "basic";
    public const string Presence = "presence";
    public const string Loopback = "loopback";
    public const string Declared = "declared";
}
