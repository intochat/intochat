using System.Collections.Concurrent;
using System.Security;
using IntoChat.Capabilities.Http;
using IntoChat.Capabilities.Secrets;
using IntoChat.Modules.Infrastructure.Secrets.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Yarp.ReverseProxy.Forwarder;

namespace IntoChat.Modules.Workspace.DevBox;

internal sealed record SlotProxyApiRoute(
    string HostKey,
    Uri UpstreamBaseUri,
    VaultSecretRef SecretRef,
    string HeaderName = "Authorization",
    string HeaderValuePrefix = "Bearer ",
    IReadOnlyCollection<string>? AllowedDestinationHosts = null);

internal sealed class SlotProxyAuthBridge : IAsyncDisposable
{
    public const int DefaultProxyPort = 5390;
    public const string DefaultBindHost = "0.0.0.0";
    public const string SlotTokenHeader = "X-IntoChat-Slot-Token";
    public const string EgressClientName = "devbox.slot-proxy";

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
        IEnumerable<ICredentialVault> vaults, IOrchestratorSlotOperations? orchestratorOps = null, ExternalSecretResolver? externalSecretResolver = null,
        IEgress? egress = null, Func<HttpMessageInvoker>? upstreamClientFactory = null, IConfiguration? configuration = null, ILogger<SlotProxyAuthBridge>? logger = null)
    {
        _egress = egress; _upstreamClientFactory = upstreamClientFactory; _logger = logger;
        _defaultBindHost = string.IsNullOrWhiteSpace(configuration?["IntoChatOS:DevContainers:HostGatewayBindAddress"])
            ? DefaultBindHost : configuration!["IntoChatOS:DevContainers:HostGatewayBindAddress"]!.Trim();
        _configuredProxyPort = int.TryParse(configuration?["IntoChatOS:DevContainers:HostGatewayProxyPort"] ?? configuration?["IntoChatOS:DevContainers:ProxyPort"], out var p) && p > 0 ? p : DefaultProxyPort;
        _helper = new(vaults ?? [], orchestratorOps, externalSecretResolver, configuration?["IntoChatOS:DevContainers:GitForgeSecretRef"], logger);

        var openRouterRef = configuration?["IntoChatOS:DevContainers:OpenRouterSecretRef"] ?? "pinvault://openrouter-api-key";
        if (Uri.TryCreate("https://openrouter.ai", UriKind.Absolute, out var openRouterUri))
        { RegisterRoute(new SlotProxyApiRoute("openrouter.ai", openRouterUri, new VaultSecretRef(openRouterRef), "Authorization", "Bearer ")); }
    }

    public string? ProxyBaseUrl => _listeningUrl;
    public Task<OrchestratorAuthUnlockResponse> UnlockGitProxyAsync(string? key, string? project, VaultSecretRef secretRef, string kind = "forge", CancellationToken ct = default) => _helper.UnlockGitProxyAsync(key, project, secretRef, kind, ct);
    public string IssueSlotProxyToken(string slotId) => _helper.IssueToken(slotId);
    public bool RevokeSlotProxyToken(string slotId) => _helper.RevokeToken(slotId);
    internal Task TryUnlockGitForgeForSlotAsync(string? project, CancellationToken ct = default) => _helper.TryUnlockGitForgeForSlotAsync(project, ct);
    internal ValueTask<string?> ResolveSecretAsync(VaultSecretRef reference, CancellationToken ct) => _helper.ResolveSecretAsync(reference, ct);
    public static Dictionary<string, string> BuildSanitizedSlotEnvironment(IReadOnlyDictionary<string, string>? requestedEnv) => SlotProxyVaultHelper.BuildSanitizedSlotEnvironment(requestedEnv);
    internal static bool IsSecretEnvVariable(string name) => SlotProxyVaultHelper.IsSecretEnvVariable(name);

    public void RegisterRoute(SlotProxyApiRoute route)
    {
        ArgumentNullException.ThrowIfNull(route);
        if (!IsDestinationHostAllowed(route, route.UpstreamBaseUri))
        {
            throw new SecurityException($"Slot reverse proxy upstream '{route.UpstreamBaseUri}' failed TLS SNI / hostname allowlist validation.");
        }
        _routes[route.HostKey.Trim().ToLowerInvariant()] = route;
    }

    internal static bool IsDestinationHostAllowed(SlotProxyApiRoute route, Uri destinationUri)
    {
        if (destinationUri.Scheme != Uri.UriSchemeHttps || destinationUri.IsLoopback || destinationUri.HostNameType != UriHostNameType.Dns)
        {
            return false;
        }
        var targetHost = destinationUri.DnsSafeHost;
        var expectedHost = route.UpstreamBaseUri.DnsSafeHost;
        if (string.IsNullOrWhiteSpace(targetHost) || !string.Equals(targetHost, expectedHost, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if (route.AllowedDestinationHosts is not { Count: > 0 } allowed) { return true; }
        return allowed.Any(host => MatchesAllowedHost(targetHost, host));
    }

    private static bool MatchesAllowedHost(string targetHost, string pattern)
    {
        var normalized = pattern.Trim();
        if (string.IsNullOrEmpty(normalized)) { return false; }
        if (normalized.StartsWith("*.", StringComparison.Ordinal))
        {
            var suffix = normalized[1..];
            return targetHost.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && targetHost.Length > suffix.Length;
        }
        return string.Equals(targetHost, normalized, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSafeRelativePath(string relativePath)
        => !string.IsNullOrEmpty(relativePath)
            && !relativePath.Contains("://", StringComparison.Ordinal)
            && !relativePath.Contains('\\', StringComparison.Ordinal)
            && !relativePath.StartsWith("//", StringComparison.Ordinal);

    public async Task<string?> PrepareSlotOnAcquireAsync(string slotId, string? project, CancellationToken ct = default)
    {
        var token = _helper.IssueToken(slotId);
        await TryEnsureProxyStartedAsync(ct).ConfigureAwait(false);
        await _helper.TryUnlockGitForgeForSlotAsync(project, ct).ConfigureAwait(false);
        return token;
    }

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
            _listeningUrl = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses.FirstOrDefault() ?? $"http://{effectiveBindHost}:{effectivePort}";
            _proxyApp = app;
            return _listeningUrl;
        }
        finally { _proxyLifecycleGate.Release(); }
    }

    private HttpMessageInvoker CreateUpstreamClient()
        => _egress is not null ? _egress.Client(EgressClientName) : new HttpMessageInvoker(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(15) });

    internal async Task HandleProxyRequestAsync(HttpContext context)
    {
        if (!_helper.IsAuthorized(context.Request)) { context.Response.StatusCode = StatusCodes.Status401Unauthorized; return; }
        if (!SlotProxyRouteHelper.TryResolveTargetRoute(context.Request, _routes, out var route, out var relativePath)
            || !IsSafeRelativePath(relativePath)
            || !IsDestinationHostAllowed(route, route.UpstreamBaseUri))
        { context.Response.StatusCode = StatusCodes.Status403Forbidden; return; }
        var destinationUri = RequestUtilities.MakeDestinationAddress(
            route.UpstreamBaseUri.AbsoluteUri.TrimEnd('/'),
            new PathString(relativePath.StartsWith('/') ? relativePath : "/" + relativePath),
            context.Request.QueryString);
        if (!IsDestinationHostAllowed(route, destinationUri))
        { context.Response.StatusCode = StatusCodes.Status403Forbidden; return; }
        var secret = await _helper.ResolveSecretAsync(route.SecretRef, context.RequestAborted).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(secret)) { context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable; return; }
        var forwarder = _forwarder ?? throw new InvalidOperationException("YARP forwarder is not initialized.");
        var client = _upstreamClient ??= _upstreamClientFactory?.Invoke() ?? CreateUpstreamClient();
        var error = await forwarder.SendAsync(context, route.UpstreamBaseUri.AbsoluteUri.TrimEnd('/'), client,
            new ForwarderRequestConfig { ActivityTimeout = TimeSpan.FromMinutes(2) },
            new SlotProxyRouteHelper.SlotSecretTransformer(route, secret, relativePath)).ConfigureAwait(false);
        if (error != ForwarderError.None && !context.Response.HasStarted) { context.Response.StatusCode = StatusCodes.Status502BadGateway; }
    }

    public async ValueTask DisposeAsync()
    {
        if (_proxyApp is { } app) { _proxyApp = null; _listeningUrl = null; await app.DisposeAsync().ConfigureAwait(false); }
        _upstreamClient?.Dispose();
        _proxyLifecycleGate.Dispose();
    }
}
