using System.Collections.Concurrent;
using System.Security;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Secrets;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Yarp.ReverseProxy.Forwarder;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal sealed record SlotProxyApiRoute(
    string HostKey,
    Uri UpstreamBaseUri,
    VaultSecretRef SecretRef,
    string HeaderName = "Authorization",
    string HeaderValuePrefix = "Bearer ");

internal sealed class SlotProxyAuthBridge : IAsyncDisposable
{
    public const int DefaultProxyPort = 5390;
    public const string DefaultBindHost = "0.0.0.0";
    public const string SlotTokenHeader = "X-IntoChat-Slot-Token";
    public const string EgressClientName = "devbox.slot-proxy";

    private static readonly HashSet<string> StrippedClientAuthHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Authorization", "Cookie", "X-Api-Key", "Proxy-Authorization", "X-Auth-Token", SlotTokenHeader, "X-IntoChat-Target-Host",
    };

    private readonly SlotProxyVaultHelper _helper;
    private readonly IEgress? _egress;
    private readonly Func<HttpMessageInvoker>? _upstreamClientFactory;
    private readonly ILogger? _logger;
    private readonly string _defaultBindHost;
    private readonly int _configuredProxyPort;
    private readonly ConcurrentDictionary<string, SlotProxyApiRoute> _routes = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _proxyLifecycleGate = new(1, 1);

    private WebApplication? _proxyApp;
    private IHttpForwarder? _forwarder;
    private HttpMessageInvoker? _upstreamClient;
    private string? _listeningUrl;

    public SlotProxyAuthBridge(
        IEnumerable<ICredentialVault> vaults,
        IOrchestratorSlotOperations? orchestratorOps = null,
        ExternalSecretResolver? externalSecretResolver = null,
        IEgress? egress = null,
        Func<HttpMessageInvoker>? upstreamClientFactory = null,
        IConfiguration? configuration = null,
        ILogger<SlotProxyAuthBridge>? logger = null)
    {
        _egress = egress;
        _upstreamClientFactory = upstreamClientFactory;
        _logger = logger;
        _defaultBindHost = string.IsNullOrWhiteSpace(configuration?["IntoChatOS:DevContainers:HostGatewayBindAddress"])
            ? DefaultBindHost : configuration!["IntoChatOS:DevContainers:HostGatewayBindAddress"]!.Trim();
        _configuredProxyPort = int.TryParse(configuration?["IntoChatOS:DevContainers:HostGatewayProxyPort"] ?? configuration?["IntoChatOS:DevContainers:ProxyPort"], out var p) && p > 0 ? p : DefaultProxyPort;
        _helper = new(vaults ?? [], orchestratorOps, externalSecretResolver, configuration?["IntoChatOS:DevContainers:GitForgeSecretRef"], logger);

        var openRouterRef = configuration?["IntoChatOS:DevContainers:OpenRouterSecretRef"] ?? "pinvault://openrouter-api-key";
        if (Uri.TryCreate("https://openrouter.ai", UriKind.Absolute, out var openRouterUri))
        {
            RegisterRoute(new SlotProxyApiRoute("openrouter.ai", openRouterUri, new VaultSecretRef(openRouterRef), "Authorization", "Bearer "));
        }
    }

    public string? ProxyBaseUrl => _listeningUrl;

    public void RegisterRoute(SlotProxyApiRoute route)
    {
        ArgumentNullException.ThrowIfNull(route);
        if (route.UpstreamBaseUri.Scheme != Uri.UriSchemeHttps) { throw new SecurityException($"Slot reverse proxy upstream '{route.UpstreamBaseUri}' must use HTTPS."); }
        _routes[route.HostKey.Trim().ToLowerInvariant()] = route;
    }

    public Task<OrchestratorAuthUnlockResponse> UnlockGitProxyAsync(string? key, string? project, VaultSecretRef secretRef, string kind = "forge", CancellationToken ct = default)
        => _helper.UnlockGitProxyAsync(key, project, secretRef, kind, ct);

    public string IssueSlotProxyToken(string slotId) => _helper.IssueToken(slotId);
    public bool RevokeSlotProxyToken(string slotId) => _helper.RevokeToken(slotId);

    public async Task<string?> PrepareSlotOnAcquireAsync(string slotId, string? project, CancellationToken ct = default)
    {
        var token = _helper.IssueToken(slotId);
        await TryEnsureProxyStartedAsync(ct).ConfigureAwait(false);
        await _helper.TryUnlockGitForgeForSlotAsync(project, ct).ConfigureAwait(false);
        return token;
    }

    internal Task TryUnlockGitForgeForSlotAsync(string? project, CancellationToken ct = default) => _helper.TryUnlockGitForgeForSlotAsync(project, ct);

    public async Task<string?> TryEnsureProxyStartedAsync(CancellationToken ct = default)
    {
        if (_proxyApp is not null && !string.IsNullOrWhiteSpace(_listeningUrl)) { return _listeningUrl; }
        try { return await StartProxyAsync(_configuredProxyPort, _defaultBindHost, ct).ConfigureAwait(false); }
        catch (IOException ex)
        {
            _logger?.LogWarning(ex, "Configured slot proxy port {Port} was unavailable on {BindHost}; falling back to ephemeral port.", _configuredProxyPort, _defaultBindHost);
            return await StartProxyAsync(0, _defaultBindHost, ct).ConfigureAwait(false);
        }
    }

    public async Task<string> StartProxyAsync(int? port = null, string? bindHost = null, CancellationToken ct = default)
    {
        if (_proxyApp is not null && !string.IsNullOrWhiteSpace(_listeningUrl)) { return _listeningUrl; }
        await _proxyLifecycleGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_proxyApp is not null && !string.IsNullOrWhiteSpace(_listeningUrl)) { return _listeningUrl; }
            var effectivePort = port ?? _configuredProxyPort;
            var effectiveBindHost = string.IsNullOrWhiteSpace(bindHost) ? _defaultBindHost : bindHost.Trim();
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.Services.AddHttpForwarder();
            builder.WebHost.UseUrls($"http://{effectiveBindHost}:{effectivePort}");
            var app = builder.Build();
            _forwarder = app.Services.GetRequiredService<IHttpForwarder>();
            _upstreamClient ??= _upstreamClientFactory?.Invoke() ?? CreateUpstreamClient();
            app.Map("/{**catchAll}", HandleProxyRequestAsync);
            await app.StartAsync(ct).ConfigureAwait(false);
            var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
            _listeningUrl = addresses?.Addresses.FirstOrDefault() ?? $"http://{effectiveBindHost}:{effectivePort}";
            _proxyApp = app;
            return _listeningUrl;
        }
        finally { _proxyLifecycleGate.Release(); }
    }

    private HttpMessageInvoker CreateUpstreamClient()
        => _egress is not null
            ? _egress.Client(EgressClientName)
            : new HttpMessageInvoker(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(15) });

    internal async Task HandleProxyRequestAsync(HttpContext context)
    {
        if (!_helper.IsAuthorized(context.Request)) { context.Response.StatusCode = StatusCodes.Status401Unauthorized; return; }
        if (!TryResolveTargetRoute(context.Request, out var route, out var relativePath)
            || route.UpstreamBaseUri.Scheme != Uri.UriSchemeHttps)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        var secret = await _helper.ResolveSecretAsync(route.SecretRef, context.RequestAborted).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(secret)) { context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable; return; }
        var forwarder = _forwarder ?? throw new InvalidOperationException("YARP forwarder is not initialized.");
        var client = _upstreamClient ??= _upstreamClientFactory?.Invoke() ?? CreateUpstreamClient();
        var error = await forwarder.SendAsync(context, route.UpstreamBaseUri.AbsoluteUri.TrimEnd('/'), client,
            new ForwarderRequestConfig { ActivityTimeout = TimeSpan.FromMinutes(2) },
            new SlotSecretTransformer(route, secret, relativePath)).ConfigureAwait(false);
        if (error != ForwarderError.None && !context.Response.HasStarted)
        {
            context.Response.StatusCode = StatusCodes.Status502BadGateway;
        }
    }

    internal ValueTask<string?> ResolveSecretAsync(VaultSecretRef reference, CancellationToken ct) => _helper.ResolveSecretAsync(reference, ct);
    public static Dictionary<string, string> BuildSanitizedSlotEnvironment(IReadOnlyDictionary<string, string>? requestedEnv) => SlotProxyVaultHelper.BuildSanitizedSlotEnvironment(requestedEnv);
    internal static bool IsSecretEnvVariable(string name) => SlotProxyVaultHelper.IsSecretEnvVariable(name);

    private bool TryResolveTargetRoute(HttpRequest request, out SlotProxyApiRoute route, out string relativePath)
    {
        route = null!;
        relativePath = "/";
        var rawPath = request.Path.Value ?? "/";
        if (request.Headers.TryGetValue("X-IntoChat-Target-Host", out var headerHost) && !string.IsNullOrWhiteSpace(headerHost.ToString()))
        {
            if (_routes.TryGetValue(headerHost.ToString().Trim().ToLowerInvariant(), out route!)) { relativePath = rawPath; return true; }
        }
        const string prefix = "/proxy/";
        if (rawPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            var remainder = rawPath[prefix.Length..];
            var slash = remainder.IndexOf('/');
            var hostSegment = (slash >= 0 ? remainder[..slash] : remainder).Trim().ToLowerInvariant();
            if (_routes.TryGetValue(hostSegment, out route!)) { relativePath = slash >= 0 ? remainder[slash..] : "/"; return true; }
        }
        return false;
    }

    public async ValueTask DisposeAsync()
    {
        if (_proxyApp is { } app) { _proxyApp = null; _listeningUrl = null; await app.DisposeAsync().ConfigureAwait(false); }
        _upstreamClient?.Dispose();
        _proxyLifecycleGate.Dispose();
    }

    private sealed class SlotSecretTransformer(SlotProxyApiRoute route, string secret, string relativePath) : HttpTransformer
    {
        public override async ValueTask TransformRequestAsync(HttpContext httpContext, HttpRequestMessage proxyRequest, string destinationPrefix, CancellationToken cancellationToken)
        {
            await base.TransformRequestAsync(httpContext, proxyRequest, destinationPrefix, cancellationToken).ConfigureAwait(false);
            foreach (var h in StrippedClientAuthHeaders) { proxyRequest.Headers.Remove(h); }
            proxyRequest.Headers.Host = null;
            proxyRequest.Headers.TryAddWithoutValidation(route.HeaderName, route.HeaderValuePrefix + secret);
            proxyRequest.RequestUri = RequestUtilities.MakeDestinationAddress(destinationPrefix, new PathString(relativePath.StartsWith('/') ? relativePath : "/" + relativePath), httpContext.Request.QueryString);
        }
    }
}
