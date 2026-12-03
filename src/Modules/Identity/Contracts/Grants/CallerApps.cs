namespace IntoChat.OS.Modules.Identity.Contracts.Grants;

// The first-party app keys grants are recorded under. Grant subjects only: a caller's identity is its stamped Actor.
public static class CallerApps
{
    // The assistant every Actor.Agent is granted as.
    public const string Assistant = "assistant";

    // The command-line host (IntoChat.OS.Cli) calls the edge as the app "cli" for the person its proof names.
    public const string Cli = "cli";
}
