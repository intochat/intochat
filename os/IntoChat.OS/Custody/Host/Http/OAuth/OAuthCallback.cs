using System.Diagnostics;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Capabilities.Compute;
using IntoChat.Capabilities.Connections;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Orleans;
using IntoChat.Capabilities.Identity;
using IntoChat.Host.Http.Surface;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Neurons;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.Host.Http.OAuth;

public sealed partial class OAuthCallback : IHttpSurface
{
    public const string CanonicalCallbackPath = "/integrations/oauth/callback";
    public const string RequestLogCategory = "Microsoft.AspNetCore.Hosting.Diagnostics";
    private const string IntegrationsPrefix = "/integrations/";
    private const string LegacyPrefix = "/connections/oauth/";
    private const string OAuthCallbackSuffix = "/oauth/callback";
    private const string CallbackSuffix = "/callback";

    public static bool TryMatchCallbackPath(string? path, out string connector)
    {
        connector = "";
        if (string.IsNullOrWhiteSpace(path)) { return false; }
        if (string.Equals(path, CanonicalCallbackPath, StringComparison.Ordinal)) { return true; }
        if (path.StartsWith(IntegrationsPrefix, StringComparison.Ordinal))
        {
            return TryMatchSegment(path, IntegrationsPrefix, OAuthCallbackSuffix, out connector)
                || TryMatchSegment(path, IntegrationsPrefix, CallbackSuffix, out connector);
        }
        return path.StartsWith(LegacyPrefix, StringComparison.Ordinal) && TryMatchSegment(path, LegacyPrefix, CallbackSuffix, out connector);
    }

    public void Map(IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.Use(HandleCallbackMiddlewareAsync);
    }

    private static async Task HandleCallbackMiddlewareAsync(HttpContext context, RequestDelegate next)
    {
        var path = context.Request.Path.Value ?? "";
        if (!TryMatchCallbackPath(path, out var connector)) { await next(context).ConfigureAwait(false); return; }

        Redact(context);
        LoginPage.PrivateHeaders(context);
        var productName = context.RequestServices.GetService<IOptions<OAuthConnectionsOptions>>()?.Value.ResolvedProductName ?? OAuthConnectionsOptions.DefaultProductName;
        var requests = context.RequestServices.GetRequiredService<OAuthLoginRequests>();
        var code = context.Request.Query["code"].ToString();
        var login = HttpMethods.IsGet(context.Request.Method) && !string.IsNullOrWhiteSpace(code)
            ? await requests.TryClaimAsync(context.Request.Query["state"], context.RequestAborted).ConfigureAwait(false)
            : null;
        if (login is null)
        {
            await LoginPage.WriteAsync(context, "This login link expired or was already used", $"Return to {productName} and connect again.", 400).ConfigureAwait(false);
            return;
        }
        var (_, keyConnector, _) = ConnectionKeys.Parse(login.ConnectionKey);
        if (string.IsNullOrEmpty(connector)) { connector = keyConnector; }
        else if (keyConnector != connector)
        {
            await LoginPage.WriteAsync(context, "Invalid callback", $"Return to {productName} and connect again.", 400).ConfigureAwait(false);
            return;
        }
        await CompleteLoginAsync(context, connector, productName, code, login).ConfigureAwait(false);
    }

    private static async Task CompleteLoginAsync(HttpContext context, string connector, string productName, string code, PendingLogin login)
    {
        try
        {
            var exchange = context.RequestServices.GetRequiredService<OAuthTokenExchange>();
            var flow = context.RequestServices.GetRequiredService<OAuthLoginFlow>();
            var directory = context.RequestServices.GetRequiredService<IIdentityDirectoryPort>();
            var edge = context.RequestServices.GetRequiredService<CallerAuthority>();
            if (HttpCaller.Current(context)?.For is { } present && present.Principal != login.OwnerPrincipal) { throw new UnauthorizedAccessException("The login was begun by another person."); }
            var member = await directory.Membership(login.OwnerBrain, login.OwnerPrincipal, context.RequestAborted).ConfigureAwait(false)
                ?? throw new UnauthorizedAccessException("The login's person is no longer a member of its brain.");
            using (edge.Enter(edge.RelayedPerson(member.PrincipalId, member.AccountId, new BrainId(login.OwnerBrain))))
            using (TraceContext.Enter(TraceContext.Begin(member.AccountId, new BrainId(login.OwnerBrain).Value, TraceContext.OriginOf(login.OwnerBrain, login.ConnectionKey))))
            {
                var grant = await exchange.ExchangeCodeAsync(login.ConnectionKey, login.AuthMethodId, code, login.CodeVerifier, flow.CallbackUri(connector, context.Request).AbsoluteUri, login.Target, context.RequestAborted).ConfigureAwait(false);
                await context.RequestServices.GetRequiredService<INeuronProxies>().Get<IConnectionInbound>(ConnectionKeys.IdFor(login.ConnectionKey)).AcceptGrant(grant).ConfigureAwait(false);
            }
            await LoginPage.WriteAsync(context, $"{connector} connected", $"You can close this tab. {productName} is continuing your request.", 200).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogCallbackFailed(context.RequestServices.GetRequiredService<ILogger<OAuthCallback>>(), connector, error.GetType().Name);
            await LoginPage.WriteAsync(context, $"{connector} connection needs attention", $"Return to {productName} and connect again.", 400).ConfigureAwait(false);
        }
        finally { Redact(context); }
    }

    private static bool TryMatchSegment(string path, string prefix, string suffix, out string connector)
    {
        connector = "";
        if (!path.EndsWith(suffix, StringComparison.Ordinal) || path.Length <= prefix.Length + suffix.Length) { return false; }
        var segment = path[prefix.Length..^suffix.Length];
        if (segment.Contains('/', StringComparison.Ordinal)) { return false; }
        connector = Uri.UnescapeDataString(segment);
        return !string.IsNullOrWhiteSpace(connector);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "OAuth callback for {Connector} failed ({ErrorType}).")]
    private static partial void LogCallbackFailed(ILogger logger, string connector, string errorType);

    internal static void Redact(HttpContext context)
    {
        var activity = Activity.Current;
        activity?.SetTag("url.query", null);
        activity?.SetTag("http.target", context.Request.Path.Value);
        activity?.SetTag("url.full", $"{context.Request.Scheme}://{context.Request.Host}{context.Request.Path}");
    }
}
