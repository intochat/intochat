using DigitalBrain.Access;
using Microsoft.AspNetCore.Http;

namespace IntoChat.OS.Modules.Identity.Edge;

public interface ICallerProof
{
    string Kind { get; }

    Caller? Prove(HttpContext http);
}

public sealed class CallerProofs(IEnumerable<ICallerProof> proofs)
{
    private readonly IReadOnlyList<ICallerProof> _proofs = [.. proofs];

    public EdgeSession? Prove(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        foreach (var proof in _proofs)
        {
            if (proof.Prove(http) is { } caller)
            {
                return new EdgeSession(caller, proof.Kind);
            }
        }

        return null;
    }
}

public sealed record EdgeSession(Caller Caller, string Proof)
{
    public const string ProofClaim = "intoChat.proof";

    internal const string ItemKey = "IntoChatOS.Edge.Session";

    public static EdgeSession? Current(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        return http.Items.TryGetValue(ItemKey, out var value) ? value as EdgeSession : null;
    }

    internal static void Set(HttpContext http, EdgeSession session)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(session);
        http.Items[ItemKey] = session;
    }
}
