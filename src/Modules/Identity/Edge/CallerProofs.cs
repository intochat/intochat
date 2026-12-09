using Microsoft.AspNetCore.Http;

namespace IntoChat.OS.Modules.Identity.Edge;

/// <summary>
/// The ordered proof chain. Registration order is the precedence: whichever proof answers first is the session.
/// </summary>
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
