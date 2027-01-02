using IntoChat.Sdk.Cloud.Boot;
using IntoChat.Sdk.Sandbox.Hosting;

namespace IntoChat.Client;

public enum CliProofKind { Presence, Basic, Session }

public sealed record CliProof(CliProofKind Kind, string Value)
{
    public const string DefaultBase = "http://localhost:5080";
    public const string PresenceVariable = "INTOCHAT_PRESENCE";
    public const string BasicVariable = "INTOCHAT_BASIC";
    public const string SessionVariable = "INTOCHAT_SESSION";

    public static CliProof? From(Func<string, string?> environment, Uri target)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(target);
        if (environment(PresenceVariable) is { Length: > 0 } presence) { return new(CliProofKind.Presence, presence); }
        if (environment(BasicVariable) is { Length: > 0 } basic)
        {
            if (!basic.Contains(':', StringComparison.Ordinal)) { throw new ArgumentException($"{BasicVariable} must be user:password."); }
            return new(CliProofKind.Basic, basic);
        }
        if (environment(SessionVariable) is { Length: > 0 } session)
        {
            if (!session.Contains('=', StringComparison.Ordinal)) { throw new ArgumentException($"{SessionVariable} must be the session cookie as name=value."); }
            return new(CliProofKind.Session, session);
        }
        return target.IsLoopback ? DiscoverLocalPresence(environment) : null;
    }

    public static void Refuse(CliProof? proof, Uri target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (proof is { Kind: CliProofKind.Presence } && !target.IsLoopback)
        {
            throw new ArgumentException($"A presence proof goes to this machine only, not to {target}; use {BasicVariable} or {SessionVariable} for a remote install.");
        }
    }

    private static CliProof? DiscoverLocalPresence(Func<string, string?> environment)
    {
        var userProfile = environment("USERPROFILE") is { Length: > 0 } profile ? profile : environment("HOME") ?? "";
        var home = SovereignHome.Resolve(key => environment(Variable(key)), environment: environment, userProfile: userProfile);
        var requested = home.Requested is not null;
        var (path, configured) = PresenceFile.Locate(
            key => environment(Variable(key)),
            home.IsInMemory || (!requested && userProfile.Length == 0) ? null : home.RootPath,
            requested);
        try
        {
            if (PresenceFile.ReadToken(path) is { } token)
            {
                return new CliProof(CliProofKind.Presence, token);
            }

            if (!configured && environment("USERPROFILE") is { Length: > 0 } windowsProfile)
            {
                var aspire = PresenceFile.Under(Path.Combine(windowsProfile, ".intochat-aspire"));
                if (PresenceFile.ReadToken(aspire) is { } aspireToken)
                {
                    return new CliProof(CliProofKind.Presence, aspireToken);
                }
            }

            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static string Variable(string settingKey) => settingKey.Replace(":", "__", StringComparison.Ordinal);

    public IEnumerable<KeyValuePair<string, string>> Headers() => Kind switch
    {
        CliProofKind.Presence => [new(PresenceProof.HeaderName, Value)],
        CliProofKind.Basic => [new("Authorization", "Basic " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(Value)))],
        CliProofKind.Session => [new("Cookie", Value)],
        _ => [],
    };

    public override string ToString() => $"{Kind} proof";
}
