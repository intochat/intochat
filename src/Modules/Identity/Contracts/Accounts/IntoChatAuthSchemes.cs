namespace IntoChat.OS.Modules.Identity.Contracts.Accounts;

/// <summary>
/// ASP.NET Core authentication scheme names for IntoChat OS. There are exactly two: the browser cookie and the local
/// edge scheme (which composes every non-cookie proof). Add a proof, not a scheme.
/// </summary>
public static class IntoChatAuthSchemes
{
    public const string Policy = "IntoChatOS.Policy";
    public const string LocalEdge = "IntoChatOS.LocalEdge";
}
