using DigitalBrain.Access;
using Microsoft.AspNetCore.Http;

namespace IntoChat.OS.Modules.Identity.Edge;

/// <summary>
/// The one answer to "who is calling this request, and how was it proved?" — resolved once at the edge and
/// carried on <see cref="HttpContext"/>; every downstream edge (MCP filters, tools) reads it instead of re-authenticating.
/// </summary>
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
