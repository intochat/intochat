using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Boot.Contracts;

namespace IntoChat.OS.Client;

public enum CliProofKind { Presence, Basic, Session }

/// <summary>
/// How a script or client proves who is calling at the kernel edge. The presence token is the local proof
/// (the person at this machine); a Basic credential or a session cookie reaches a remote install.
/// </summary>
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
        var (path, configured) = PresenceFile.Locate(
            key => environment(Variable(key)),
            environment("USERPROFILE") is { Length: > 0 } profile ? profile : environment("HOME") ?? "");
        try
        {
            if (PresenceFile.ReadToken(path) is { } token)
            {
                return new CliProof(CliProofKind.Presence, token);
            }

            // Aspire run mode keeps its own home (~/.intochat-aspire), so a client that knows only the default
            // home finds no token. Read the Aspire home too before giving up.
            if (!configured && environment("USERPROFILE") is { Length: > 0 } userProfile)
            {
                var aspire = PresenceFile.Under(Path.Combine(userProfile, ".intochat-aspire"));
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
