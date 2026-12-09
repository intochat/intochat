using DigitalBrain.Access;
using Microsoft.AspNetCore.Http;

namespace IntoChat.OS.Modules.Identity.Edge;

/// <summary>
/// One way the edge can prove who is calling. Proofs are ordered by registration and the first that answers wins;
/// every credential-reading implementation lives behind this port.
/// </summary>
public interface ICallerProof
{
    /// <summary>The proof kind recorded on <see cref="EdgeSession"/> (see <see cref="IntoChat.OS.Modules.Identity.Contracts.Accounts.CallerProofKinds"/>).</summary>
    string Kind { get; }

    /// <summary>The caller this proof establishes for <paramref name="http"/>, or <c>null</c> when it does not apply.</summary>
    Caller? Prove(HttpContext http);
}
