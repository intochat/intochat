using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using Microsoft.AspNetCore.Http;

namespace IntoChat.Identity.Edge;

public interface ICallerProof
{
    string Kind { get; }

    Caller? Prove(HttpContext http);
}

public sealed class CallerProofs(IEnumerable<ICallerProof> proofs)
{
    private readonly IReadOnlyList<ICallerProof> _proofs = [.. proofs];

    public CallerSession? Prove(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        foreach (var proof in _proofs)
        {
            if (proof.Prove(http) is { } caller)
            {
                return new CallerSession(caller, proof.Kind);
            }
        }

        return null;
    }
}

public sealed record CallerSession(Caller Caller, string Proof)
{
    public const string ProofClaim = "intoChat.proof";

    internal const string ItemKey = "IntoChatOS.Edge.Session";

    public static CallerSession? Current(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        return http.Items.TryGetValue(ItemKey, out var value) ? value as CallerSession : null;
    }

    internal static void Set(HttpContext http, CallerSession session)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(session);
        http.Items[ItemKey] = session;
    }
}
