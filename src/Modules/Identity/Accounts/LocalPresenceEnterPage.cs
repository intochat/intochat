using System.Security.Cryptography;
using System.Text;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace IntoChat.OS.Modules.Identity.Accounts;

// A plain browser opening a kernel page from the Aspire dashboard carries no presence proof, so Open posture answers 401.
// The dashboard link lands here with the run's token in the fragment (never sent to the server, never in a Referer), as the
// web shell's #presence= does. The page exchanges it same-origin for the IntoChatPresence cookie, then navigates to the target
// from this origin, so the SameSite=Strict cookie and the same-origin check both hold on the next request.
internal static class LocalPresenceEnterPage
{
    private const string Script = """
        (async () => {
          const p = new URLSearchParams(location.hash.slice(1));
          history.replaceState(null, '', location.pathname);
          const t = p.get('target') || '/';
          const target = /^\/(?![\/\\])/.test(t) && !/[\u0000-\u001f\u007f]/.test(t) ? t : '/';
          const r = await fetch('/auth/local-presence', { method: 'POST', credentials: 'same-origin',
            headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ token: p.get('presence') || '' }) });
          if (r.ok) { location.replace(target); return; }
          document.getElementById('m').textContent = 'This link has no valid presence token. Open it again from the Aspire dashboard of the running AppHost.';
        })();
        """;

    private static readonly string Html = $"""
        <!doctype html>
        <html><head><meta charset="utf-8"><title>IntoChat OS</title></head>
        <body><p id="m">Signing in…</p><script>{Script}</script></body></html>
        """;

    private static readonly string Policy =
        $"default-src 'none'; script-src 'sha256-{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(Script)))}'; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";

    public static void Map(IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        routes.MapGet(PresenceProof.EnterPath, static http =>
        {
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers.ContentSecurityPolicy = Policy;
            http.Response.Headers["Referrer-Policy"] = "no-referrer";
            http.Response.ContentType = "text/html; charset=utf-8";
            return http.Response.WriteAsync(Html, http.RequestAborted);
        }).AllowAnonymous();
    }
}
