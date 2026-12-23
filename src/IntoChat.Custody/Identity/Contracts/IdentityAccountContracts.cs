using IntoChat.Capabilities.Identity;

namespace IntoChat.Capabilities.Identity;

public static class AuthKeys
{
    public const string SectionName = "IntoChatOS:Auth";
    public const string Posture = SectionName + ":Posture";
    public const string Username = SectionName + ":Username";
    public const string Password = SectionName + ":Password";
    public const string AllowOpenOnNetwork = SectionName + ":AllowOpenOnNetwork";
    public const string TrustedIssuers = SectionName + ":TrustedIssuers";
    public const string ExternalReturnOrigins = SectionName + ":ExternalReturnOrigins";
    public const string Day0EphemeralTry = SectionName + ":Day0EphemeralTry";
    public const string Google = SectionName + ":Google";
    public const string ServiceSigner = SectionName + ":ServiceSigner";
}

public sealed class CallerAuthOptions
{
    public const string SectionName = "IntoChatOS:Edge";

    public bool TrustLoopbackAgents { get; set; }
}

public static class CallerProofKinds
{
    public const string Cookie = "cookie";
    public const string Basic = "basic";
    public const string Presence = "presence";
    public const string Loopback = "loopback";
    public const string Declared = "declared";
}

public sealed class IdentityHostOptions
{
    public const string SectionName = "IntoChatOS:Identity";

    public static string Key(string property) => SectionName + ":" + property;

    public string CookieName { get; set; } = "os.session";
    public string ProtectionApplicationName { get; set; } = "os.v1";
    public string ProtectionContainerName { get; set; } = "os-protection-v1";
    public bool BuiltInPasswordEndpoints { get; set; } = true;

    public bool Validate() => !string.IsNullOrWhiteSpace(CookieName)
        && !string.IsNullOrWhiteSpace(ProtectionApplicationName)
        && !string.IsNullOrWhiteSpace(ProtectionContainerName);
}

public static class IntoChatAuthSchemes
{
    public const string Policy = "IntoChatOS.Policy";
    public const string LocalCaller = "IntoChatOS.LocalEdge";
}

public static class OwnerActs
{
    public const string Share = "files.share";
    public const string Interrupt = "ai.context-interrupt";
    public const string WebhooksTunnel = "webhooks.tunnel";
}
