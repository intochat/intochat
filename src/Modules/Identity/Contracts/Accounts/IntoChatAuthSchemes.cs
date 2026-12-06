namespace IntoChat.OS.Modules.Identity.Contracts.Accounts;

/// <summary>
/// ASP.NET Core authentication scheme names for IntoChat OS.
/// </summary>
public static class IntoChatAuthSchemes
{
    public const string Policy = "IntoChatOS.Policy";
    public const string McpPolicy = "IntoChatOS.McpPolicy";
    public const string Basic = "IntoChatOS.Basic";
    public const string LocalOwner = "IntoChatOS.LocalOwner";
    public const string LocalLoopbackMcp = "IntoChatOS.LocalLoopbackMcp";
}
