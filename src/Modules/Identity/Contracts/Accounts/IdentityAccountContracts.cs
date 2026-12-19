using DigitalBrain.Brains;
using IntoChat.OS.Modules.Identity.Contracts.Grants;

namespace IntoChat.OS.Modules.Identity.Contracts.Accounts;

public static class ActingApp
{
    public const string HeaderName = "X-IntoChat-App";

    public static bool IsEdgeApp(string? key) => string.Equals(key, CallerApps.Cli, StringComparison.Ordinal)
        || (key is { Length: > 7 } && key.StartsWith("script.", StringComparison.Ordinal) && key.Skip(7).All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.'));
}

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

public sealed class EdgeOptions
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

public sealed class EphemeralBrainOptions
{
    public const string SectionName = "IntoChatOS:Ephemeral";

    public int MaxMemoryBytes { get; set; } = BrainResidency.Ephemeral.DefaultMaxMemoryBytes;
    public TimeSpan IdleTtl { get; set; } = BrainResidency.Ephemeral.DefaultIdleTtl;
    public int MaxTrialTurns { get; set; } = BrainResidency.Ephemeral.DefaultMaxTrialTurns;
    public int MaxActiveBrains { get; set; } = 512;
    public long TotalMemoryBudgetBytes { get; set; } = 512L * 1024 * 1024;
    public int MintPerMinutePerIpPrefix { get; set; } = 20;
    public TimeSpan SweepInterval { get; set; } = TimeSpan.FromMinutes(1);

    public BrainResidency.Ephemeral ToResidency() => new(MaxMemoryBytes, IdleTtl, MaxTrialTurns);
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
    public const string LocalEdge = "IntoChatOS.LocalEdge";
}

public static class OwnerActs
{
    public const string Share = "files.share";
    public const string Interrupt = "ai.context-interrupt";
    public const string WebhooksTunnel = "webhooks.tunnel";
}
